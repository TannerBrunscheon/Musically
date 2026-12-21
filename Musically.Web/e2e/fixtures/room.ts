import { expect, type Page } from '@playwright/test';
import { matchSeededTrack, type SeededTrack } from './tracks';

export interface CreatedRoom {
  roomCode: string;
  stageUrl: string;
}

/**
 * Creates a game room from the Host Setup screen using the local seeded playlist
 * and returns the room code and signed Stage display URL.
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
  } = {},
): Promise<CreatedRoom> {
  await hostPage.goto(options.url ?? '/host', { waitUntil: 'networkidle' });

  if (options.teamsMode) {
    await hostPage
      .getByTestId('match-event-settings-section')
      .getByRole('button', { name: /^Teams\b/i })
      .click();
  }

  if (options.eventTitle) {
    await hostPage.getByRole('textbox', { name: /Event Title/i }).fill(options.eventTitle);
  }

  if (options.totalRounds !== undefined) {
    await hostPage.getByRole('spinbutton', { name: /Game Rounds/i }).fill(String(options.totalRounds));
  }

  if (options.songsPerRound !== undefined) {
    await hostPage.getByRole('spinbutton', { name: /Songs per Round/i }).fill(String(options.songsPerRound));
  }

  if (options.countsTowardStandings === false) {
    await hostPage.getByLabel(/Counts Toward Standings/i).uncheck();
  }

  await hostPage.getByRole('button', { name: /Create (Game )?Room/i }).first().click();

  await hostPage.waitForURL(/\/host\/[A-Z0-9]+/i, { timeout: 20_000 });
  const match = hostPage.url().match(/\/host\/([A-Z0-9]+)/i);
  if (!match) {
    throw new Error(`Could not extract roomCode from URL: ${hostPage.url()}`);
  }
  const roomCode = match[1]!.toUpperCase();

  await expect(hostPage.getByTestId('start-round-one-btn')).toBeVisible({ timeout: 20_000 });

  const token = await hostPage.evaluate(
    (code) => window.sessionStorage.getItem(`musically.displayToken.${code}`),
    roomCode,
  );
  const stageUrl = token
    ? `/stage/${roomCode}?dt=${encodeURIComponent(token)}`
    : `/stage/${roomCode}`;

  return { roomCode, stageUrl };
}

export async function joinRoomAsPlayer(
  playerPage: Page,
  roomCode: string,
  displayName: string,
): Promise<void> {
  await playerPage.goto(`/play/${roomCode}`, { waitUntil: 'networkidle' });
  await playerPage.getByLabel(/Room Code/i).fill(roomCode);
  await playerPage.getByLabel(/Your Username/i).fill(displayName);
  await playerPage.getByRole('button', { name: /Join Room/i }).click();
  await expect(playerPage.locator('#app')).toContainText(roomCode, { timeout: 15_000 });
}

export async function readActiveTrackOnHost(hostPage: Page): Promise<SeededTrack> {
  await expect
    .poll(
      async () => {
        const text = await hostPage.locator('#app').innerText();
        return matchSeededTrack(text) ?? null;
      },
      { timeout: 20_000, message: 'Timed out waiting for active seeded track on Host monitor' },
    )
    .not.toBeNull();

  const text = await hostPage.locator('#app').innerText();
  const found = matchSeededTrack(text);
  if (!found) {
    throw new Error('Could not identify seeded track from Host monitor text.');
  }
  return found;
}

export async function submitPlayerGuess(playerPage: Page, guess: string): Promise<void> {
  const input = playerPage
    .getByPlaceholder(/Guess song title or artist|Song solved! Now guess|Artist solved! Now guess/i)
    .first();
  await expect(input).toBeEnabled({ timeout: 15_000 });
  await input.fill(guess);
  await playerPage.getByRole('button', { name: /^Guess$/i }).click();
}
