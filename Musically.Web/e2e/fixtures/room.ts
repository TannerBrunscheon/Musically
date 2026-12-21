import { expect, type Browser, type Page } from '@playwright/test';
import { matchSeededTrack, type SeededTrack } from './tracks';

export interface CreatedRoom {
  roomCode: string;
  stageUrl: string;
}

/**
 * Creates a game room from the Host Setup screen using the local seeded playlist
 * and extracts the room code and signed Stage display URL.
 */
export async function createHostRoom(
  hostPage: Page,
  options: {
    url?: string;
    totalRounds?: number;
    songsPerRound?: number;
    teamsMode?: boolean;
    eventTitle?: string;
    countsTowardStandings?: boolean;
    setupHook?: (page: Page) => Promise<void>;
  } = {},
): Promise<CreatedRoom> {
  await hostPage.goto(options.url ?? '/host', { waitUntil: 'networkidle' });

  if (options.teamsMode) {
    const teamsBtn = hostPage
      .getByTestId('match-event-settings-section')
      .getByRole('button', { name: /^Teams\b/i });
    await teamsBtn.click();
  }

  if (options.eventTitle) {
    const titleInput = hostPage.locator('input[placeholder*="Event"], input[placeholder*="Trivia Night"]').first();
    if (await titleInput.count()) {
      await titleInput.fill(options.eventTitle);
    }
  }

  if (options.totalRounds !== undefined) {
    const roundsInput = hostPage.locator('#totalRoundsInput, input[id*="rounds" i]').first();
    if (await roundsInput.count()) {
      await roundsInput.fill(String(options.totalRounds));
    }
  }

  if (options.songsPerRound !== undefined) {
    const songsInput = hostPage.locator('#songsPerRoundInput, input[id*="songs" i]').first();
    if (await songsInput.count()) {
      await songsInput.fill(String(options.songsPerRound));
    }
  }

  if (options.countsTowardStandings === false) {
    const toggle = hostPage.getByLabel(/Counts Toward Standings/i);
    if (await toggle.count()) {
      await toggle.uncheck();
    }
  }

  if (options.setupHook) {
    await options.setupHook(hostPage);
  }

  const createBtn = hostPage.getByRole('button', { name: /Create (Game )?Room/i }).first();
  await createBtn.click();

  await hostPage.waitForURL(/\/host\/[A-Z0-9]+/i, { timeout: 20_000 });
  const match = hostPage.url().match(/\/host\/([A-Z0-9]+)/i);
  if (!match) {
    throw new Error(`Could not extract roomCode from URL: ${hostPage.url()}`);
  }
  const roomCode = match[1]!.toUpperCase();

  await hostPage.getByTestId('start-round-one-btn').waitFor({ state: 'visible', timeout: 20_000 });

  // Copy stage link via clipboard or read from any /stage/ link rendered in DOM
  let stageUrl = await hostPage.evaluate((code) => {
    const anchors = Array.from(document.querySelectorAll('a[href*="/stage/"]')) as HTMLAnchorElement[];
    if (anchors[0]?.href) {
      return anchors[0].href;
    }
    const token = window.sessionStorage.getItem(`musically.displayToken.${code}`);
    return token ? `${window.location.origin}/stage/${code}?dt=${encodeURIComponent(token)}` : '';
  }, roomCode);

  if (!stageUrl) {
    const stageBtn = hostPage.getByRole('button', { name: /Copy Stage Link/i });
    if (await stageBtn.count()) {
      await hostPage.context().grantPermissions(['clipboard-read', 'clipboard-write']).catch(() => {});
      await stageBtn.click();
      stageUrl = await hostPage.evaluate(() => navigator.clipboard.readText()).catch(() => '');
    }
  }

  if (!stageUrl) {
    stageUrl = `/stage/${roomCode}`;
  }

  return { roomCode, stageUrl };
}

export async function openStagePage(browser: Browser, baseURL: string, stageUrl: string): Promise<Page> {
  const ctx = await browser.newContext({ baseURL });
  const page = await ctx.newPage();
  const target = stageUrl.startsWith('http') ? stageUrl : `${baseURL}${stageUrl}`;
  await page.goto(target, { waitUntil: 'networkidle' });
  await expect(page.locator('#app')).toBeVisible();
  return page;
}

export async function joinRoomAsPlayer(
  playerPage: Page,
  roomCode: string,
  displayName: string,
): Promise<void> {
  await playerPage.goto(`/play/${roomCode}`, { waitUntil: 'networkidle' });
  await playerPage.locator('#playerRoomCode').fill(roomCode);
  await playerPage.locator('#playerDisplayName').fill(displayName);
  await playerPage.getByRole('button', { name: /Join Room/i }).click();
  await expect(playerPage.locator('body')).toContainText(roomCode, { timeout: 15_000 });
}

export async function readActiveTrackOnHost(hostPage: Page): Promise<SeededTrack> {
  await expect
    .poll(
      async () => {
        const body = await hostPage.locator('body').innerText();
        return matchSeededTrack(body) ?? null;
      },
      { timeout: 20_000, message: 'Timed out waiting for active seeded track on Host monitor' },
    )
    .not.toBeNull();

  const body = await hostPage.locator('body').innerText();
  const found = matchSeededTrack(body);
  if (!found) {
    throw new Error('Could not identify seeded track from Host monitor text.');
  }
  return found;
}

export async function submitPlayerGuess(playerPage: Page, guess: string): Promise<void> {
  const input = playerPage.locator('input[placeholder*="Guess" i], input[placeholder*="Song solved" i], input[placeholder*="Artist solved" i]').first();
  await expect(input).toBeEnabled({ timeout: 15_000 });
  await input.fill(guess);
  await playerPage.getByRole('button', { name: /^Guess$/i }).click();
}
