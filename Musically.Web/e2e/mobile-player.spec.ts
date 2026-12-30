import type { Page } from '@playwright/test';
import { uniqueSuffix } from './fixtures/auth';
import { assertDarkModeContrast } from './fixtures/health';
import { createHostRoom, joinRoomAsPlayer } from './fixtures/room';
import { expect, test } from './fixtures/test';

const MOBILE_VIEWPORTS = [
  { name: '360x640', width: 360, height: 640 },
  { name: '375x667', width: 375, height: 667 },
  { name: '390x844', width: 390, height: 844 },
] as const;

async function assertNoHorizontalOverflow(page: Page, contextLabel: string): Promise<void> {
  const metrics = await page.evaluate(() => ({
    scrollWidth: document.documentElement.scrollWidth,
    innerWidth: window.innerWidth,
  }));
  expect(
    metrics.scrollWidth,
    `Horizontal overflow in ${contextLabel}: scrollWidth=${metrics.scrollWidth} > innerWidth=${metrics.innerWidth}`,
  ).toBeLessThanOrEqual(metrics.innerWidth);
}

async function assertInputFontSizeAtLeast16(page: Page, selector: string, label: string): Promise<void> {
  const fontSizePx = await page.locator(selector).first().evaluate((el) =>
    Number.parseFloat(window.getComputedStyle(el).fontSize),
  );
  expect(fontSizePx, `${label} font-size (${fontSizePx}px) must be >= 16px`).toBeGreaterThanOrEqual(16);
}

async function assertTouchTargetAtLeast44(page: Page, selector: string, label: string): Promise<void> {
  const box = await page.locator(selector).first().boundingBox();
  expect(box, `${label} should be visible`).not.toBeNull();
  expect(box!.height, `${label} height (${box!.height}px) must be >= 44px`).toBeGreaterThanOrEqual(44);
  expect(box!.width, `${label} width (${box!.width}px) must be >= 44px`).toBeGreaterThanOrEqual(44);
}

test.describe('Mobile-First Player Experience (#40)', () => {
  test('fits cleanly across 360x640, 375x667, and 390x844 with safe inputs, touch targets, header chat, and zero overflow', async ({
    createUser,
    createGuestPage,
  }) => {
    const hostSuffix = uniqueSuffix();
    const { context: hostCtx, page: hostPage } = await createUser({
      email: `e2e-host-mobile-${hostSuffix}@example.com`,
      displayName: `HostMobile-${hostSuffix}`,
    });
    const stagePage = await hostCtx.newPage();

    const { context: playerCtx, page: playerPage } = await createGuestPage();
    try {
      await playerPage.setViewportSize({ width: 360, height: 640 });
      const { roomCode, stageUrl } = await createHostRoom(hostPage, {
        totalRounds: 1,
        songsPerRound: 1,
      });
      await stagePage.goto(stageUrl, { waitUntil: 'networkidle' });

      // QR-link join screen checks
      await playerPage.goto(`/play/${roomCode}`, { waitUntil: 'networkidle' });
      await expect(playerPage.getByText(`Room ${roomCode} ready. Confirm your name and jump in.`)).toBeVisible();
      await assertNoHorizontalOverflow(playerPage, 'join-360x640');
      await assertInputFontSizeAtLeast16(playerPage, '#playerRoomCode', 'Room Code input');
      await assertInputFontSizeAtLeast16(playerPage, '#playerDisplayName', 'Display Name input');
      await assertTouchTargetAtLeast44(playerPage, 'button[type="submit"]', 'Join Room button');

      await joinRoomAsPlayer(playerPage, roomCode, `Mob-${hostSuffix.slice(0, 6)}`);

      // Global navbar must collapse on mobile inside a room
      await expect(playerPage.locator('.ms-navbar')).toBeHidden();
      await expect(playerPage.getByTestId('player-room-header')).toBeVisible();
      await assertTouchTargetAtLeast44(
        playerPage,
        '[data-testid="player-header-chat-btn"]',
        'Header Chat button',
      );
      await assertTouchTargetAtLeast44(
        playerPage,
        '[data-testid="player-leave-btn"]',
        'Header Leave button',
      );
      await assertNoHorizontalOverflow(playerPage, 'lobby-360x640');

      // Start Round 1 and sweep all 3 target portrait viewports
      await hostPage.getByTestId('start-round-one-btn').click();
      await expect(playerPage.getByTestId('player-guess-input')).toBeVisible({ timeout: 15_000 });

      for (const vp of MOBILE_VIEWPORTS) {
        await playerPage.setViewportSize({ width: vp.width, height: vp.height });
        await assertNoHorizontalOverflow(playerPage, `playing-${vp.name}`);
        await assertInputFontSizeAtLeast16(
          playerPage,
          '[data-testid="player-guess-input"]',
          `Guess input (${vp.name})`,
        );
        await assertTouchTargetAtLeast44(
          playerPage,
          '[data-testid="player-guess-submit"]',
          `Guess button (${vp.name})`,
        );
      }

      // Open mobile chat bottom sheet via sticky header icon and verify >= 16px input
      await playerPage.setViewportSize({ width: 375, height: 667 });
      await playerPage.getByTestId('player-header-chat-btn').click();
      await expect(playerPage.getByTestId('player-chat-drawer')).toBeVisible();
      await assertInputFontSizeAtLeast16(
        playerPage,
        '[data-testid="player-chat-input"]',
        'Mobile chat input',
      );
      await assertNoHorizontalOverflow(playerPage, 'chat-sheet-375x667');
      await assertDarkModeContrast(playerPage, 'mobile player chat sheet');
      await playerPage.getByRole('button', { name: 'Close chat drawer' }).click();

      // Finish game and verify mobile Finished summary & claim button overflow/targets
      await hostPage.getByRole('button', { name: /Skip/i }).first().click();
      await expect(playerPage.getByTestId('player-round-summary-banner')).toBeVisible({
        timeout: 15_000,
      });
      await assertNoHorizontalOverflow(playerPage, 'summary-375x667');

      await hostPage.getByRole('button', { name: /^End Game$/i }).click();
      await hostPage.getByRole('button', { name: /Confirm End Game/i }).click();
      await expect(playerPage.getByText('Game Over!')).toBeVisible({ timeout: 15_000 });
      await assertNoHorizontalOverflow(playerPage, 'finished-375x667');
    } finally {
      await stagePage.close();
      await playerCtx.close();
    }
  });
});
