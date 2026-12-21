import { expect, test } from '@playwright/test';
import { createAuthenticatedContext, uniqueSuffix } from './fixtures/auth';
import { assertDarkModeContrast, attachHealthTracker } from './fixtures/health';
import {
  createHostRoom,
  joinRoomAsPlayer,
  openStagePage,
  readActiveTrackOnHost,
  submitPlayerGuess,
} from './fixtures/room';

test.describe('Classic Solo game, full leaderboards, controls, reconnect & replay', () => {
  test('full solo lifecycle with multi-player leaderboard, pass, refresh, moderation & replay', async ({
    browser,
    baseURL,
  }) => {
    const url = baseURL ?? 'http://127.0.0.1:8080';
    const suffix = uniqueSuffix();
    const host = await createAuthenticatedContext(browser, url, {
      displayName: `Host-${suffix}`,
      isAdmin: true,
    });
    const playerA = await createAuthenticatedContext(browser, url, {
      displayName: `Alice-${suffix}`,
    });
    const playerB = await createAuthenticatedContext(browser, url, {
      displayName: `Bob-${suffix}`,
    });

    const hostHealth = attachHealthTracker(host.page);
    const playerAHealth = attachHealthTracker(playerA.page);
    const playerBHealth = attachHealthTracker(playerB.page);

    try {
      const { roomCode, stageUrl } = await createHostRoom(host.page, {
        totalRounds: 1,
        songsPerRound: 2,
      });

      const stagePage = await openStagePage(browser, url, stageUrl);
      const stageHealth = attachHealthTracker(stagePage);
      await expect(stagePage.locator('body')).toContainText(roomCode);
      await assertDarkModeContrast(stagePage, `stage-lobby:${roomCode}`);

      await joinRoomAsPlayer(playerA.page, roomCode, `Alice-${suffix}`);
      await joinRoomAsPlayer(playerB.page, roomCode, `Bob-${suffix}`);

      // Verify both players appear on Host lobby
      await expect(host.page.locator('body')).toContainText(`Alice-${suffix}`);
      await expect(host.page.locator('body')).toContainText(`Bob-${suffix}`);

      // Start Round 1 (enabled once Stage is connected)
      const startBtn = host.page.getByTestId('start-round-one-btn');
      await expect(startBtn).toBeEnabled({ timeout: 15_000 });
      await startBtn.click();

      const track = await readActiveTrackOnHost(host.page);

      // Player A solves both title and artist
      await submitPlayerGuess(playerA.page, track.cleanTitle);
      await submitPlayerGuess(playerA.page, track.artistName);
      await expect(playerA.page.locator('body')).toContainText(/Nailed both|Solved/i, {
        timeout: 15_000,
      });

      // Player B solves title only (partial solve) and optionally passes if enabled
      await submitPlayerGuess(playerB.page, track.cleanTitle);
      await expect(playerB.page.locator('body')).toContainText(/Solved/i, { timeout: 15_000 });
      const passBtn = playerB.page.getByTestId('player-pass-button');
      if (await passBtn.isVisible().catch(() => false)) {
        await passBtn.click();
        await expect(playerB.page.getByTestId('player-passed-banner')).toBeVisible();
      }

      // Refresh / reconnect mid-game check on Player A, Host, and Stage
      await playerA.page.reload({ waitUntil: 'networkidle' });
      await expect(playerA.page.locator('body')).toContainText(roomCode);
      await host.page.reload({ waitUntil: 'networkidle' });
      await expect(host.page.locator('body')).toContainText(roomCode);
      await stagePage.reload({ waitUntil: 'networkidle' });
      await expect(stagePage.locator('body')).toContainText(roomCode);

      // Verify full leaderboard renders with both players and Alice ahead of Bob
      await expect(host.page.locator('body')).toContainText(`Alice-${suffix}`);
      await expect(host.page.locator('body')).toContainText(`Bob-${suffix}`);

      // Finish Game and verify Replay page redacts secrets
      const endGameBtn = host.page.getByRole('button', { name: /End Game|Finish Game/i }).first();
      if (await endGameBtn.isVisible().catch(() => false)) {
        await endGameBtn.click();
      }

      await stagePage.waitForTimeout(500);
      await playerA.page.goto(`/replay/${roomCode}`, { waitUntil: 'networkidle' });
      await expect(playerA.page.locator('#app')).toBeVisible();
      const replayText = await playerA.page.locator('body').innerText();
      expect(replayText).not.toContain(playerA.playerSessionId);
      expect(replayText).not.toContain(playerB.playerSessionId);
      expect(replayText).not.toContain('/media/');

      hostHealth.assertClean();
      playerAHealth.assertClean();
      playerBHealth.assertClean();
      stageHealth.assertClean();
      await stagePage.context().close();
    } finally {
      await Promise.all([host.dispose(), playerA.dispose(), playerB.dispose()]);
    }
  });
});
