import { expect, test } from '@playwright/test';
import { createAuthenticatedContext, uniqueSuffix } from './fixtures/auth';
import { attachHealthTracker } from './fixtures/health';
import {
  createHostRoom,
  joinRoomAsPlayer,
  openStagePage,
  readActiveTrackOnHost,
  submitPlayerGuess,
} from './fixtures/room';

test.describe('Teams Mode, nested leaderboards, Theme Round, Raffle & privacy', () => {
  test('multiple teams + solo entry verify nested leaderboards and non-host privacy scrubbing', async ({
    browser,
    baseURL,
  }) => {
    const url = baseURL ?? 'http://127.0.0.1:8080';
    const suffix = uniqueSuffix();
    const host = await createAuthenticatedContext(browser, url, {
      displayName: `HostT-${suffix}`,
      isAdmin: true,
    });
    const p1 = await createAuthenticatedContext(browser, url, {
      displayName: `T1A-${suffix}`,
    });
    const p2 = await createAuthenticatedContext(browser, url, {
      displayName: `T1B-${suffix}`,
    });
    const solo = await createAuthenticatedContext(browser, url, {
      displayName: `Solo-${suffix}`,
    });

    const hostHealth = attachHealthTracker(host.page);
    const p1Health = attachHealthTracker(p1.page);
    const p2Health = attachHealthTracker(p2.page);
    const soloHealth = attachHealthTracker(solo.page);

    try {
      const { roomCode, stageUrl } = await createHostRoom(host.page, {
        totalRounds: 1,
        songsPerRound: 2,
        teamsMode: true,
        eventTitle: `E2E Team Night ${suffix}`,
      });

      const stagePage = await openStagePage(browser, url, stageUrl);
      const stageHealth = attachHealthTracker(stagePage);
      await expect(stagePage.locator('body')).toContainText(roomCode);

      await joinRoomAsPlayer(p1.page, roomCode, `T1A-${suffix}`);
      await joinRoomAsPlayer(p2.page, roomCode, `T1B-${suffix}`);
      await joinRoomAsPlayer(solo.page, roomCode, `Solo-${suffix}`);

      // Team 1 creation + join via 4-char code
      const teamName = `TeamOne-${suffix}`;
      await p1.page.getByTestId('create-team-name-input').fill(teamName);
      await p1.page.getByTestId('create-team-btn').click();
      const teamCodeEl = p1.page.getByTestId('my-team-code');
      await expect(teamCodeEl).toBeVisible({ timeout: 15_000 });
      const teamCode = (await teamCodeEl.innerText()).trim();

      await p2.page.getByTestId('join-team-code-input').fill(teamCode);
      await p2.page.getByTestId('join-team-btn').click();
      await expect(p2.page.getByTestId('my-team-code')).toContainText(teamCode, { timeout: 15_000 });

      // Start Round 1
      const startBtn = host.page.getByTestId('start-round-one-btn');
      await expect(startBtn).toBeEnabled({ timeout: 15_000 });
      await startBtn.click();

      const track = await readActiveTrackOnHost(host.page);
      await submitPlayerGuess(p1.page, track.cleanTitle);
      await submitPlayerGuess(p1.page, track.artistName);
      await submitPlayerGuess(solo.page, track.cleanTitle);

      // Verify nested team + solo entries appear on Host & Stage
      await expect(host.page.locator('body')).toContainText(teamName, { timeout: 15_000 });
      await expect(host.page.locator('body')).toContainText(`Solo-${suffix}`, { timeout: 15_000 });

      // Privacy check: non-host views must never expose playerSessionId or /media/ playback URLs
      const playerHtml = await p1.page.locator('body').innerText();
      const stageHtml = await stagePage.locator('body').innerText();
      expect(playerHtml).not.toContain(p1.playerSessionId);
      expect(playerHtml).not.toContain(p2.playerSessionId);
      expect(playerHtml).not.toContain('/media/');
      expect(stageHtml).not.toContain(p1.playerSessionId);
      expect(stageHtml).not.toContain('/media/');

      hostHealth.assertClean();
      p1Health.assertClean();
      p2Health.assertClean();
      soloHealth.assertClean();
      stageHealth.assertClean();
      await stagePage.context().close();
    } finally {
      await Promise.all([host.dispose(), p1.dispose(), p2.dispose(), solo.dispose()]);
    }
  });
});
