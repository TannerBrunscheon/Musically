import { expect, test, uniqueSuffix } from './fixtures/test';
import { assertDarkModeContrast } from './fixtures/health';
import {
  createHostRoom,
  joinRoomAsPlayer,
  readActiveTrackOnHost,
  submitPlayerGuess,
} from './fixtures/room';

test.describe('Classic Solo game, full leaderboards, controls, reconnect & replay', () => {
  test('full solo lifecycle with multi-player leaderboard, refresh, finish & replay', async ({
    createUser,
    createGuestPage,
  }) => {
    const suffix = uniqueSuffix();
    const host = await createUser({ displayName: `Host-${suffix}`, isAdmin: true });
    const playerA = await createUser({ displayName: `Alice-${suffix}` });
    const playerB = await createUser({ displayName: `Bob-${suffix}` });
    const stage = await createGuestPage();

    const { roomCode, stageUrl } = await createHostRoom(host.page, {
      totalRounds: 1,
      songsPerRound: 2,
    });

    await stage.page.goto(stageUrl, { waitUntil: 'networkidle' });
    await expect(stage.page.locator('#app')).toContainText(roomCode);
    await assertDarkModeContrast(stage.page, `stage-lobby:${roomCode}`);

    await joinRoomAsPlayer(playerA.page, roomCode, `Alice-${suffix}`);
    await joinRoomAsPlayer(playerB.page, roomCode, `Bob-${suffix}`);

    await expect(host.page.locator('#app')).toContainText(`Alice-${suffix}`);
    await expect(host.page.locator('#app')).toContainText(`Bob-${suffix}`);

    const startBtn = host.page.getByTestId('start-round-one-btn');
    await expect(startBtn).toBeEnabled({ timeout: 15_000 });
    await startBtn.click();

    const track = await readActiveTrackOnHost(host.page);

    // Player A solves both title and artist; Player B solves title only
    await submitPlayerGuess(playerA.page, track.cleanTitle);
    await expect(playerA.page.getByText(/Solved/i).first()).toBeVisible({ timeout: 15_000 });
    await submitPlayerGuess(playerA.page, track.artistName);
    await expect(playerA.page.locator('.ms-alert-success')).toContainText(/Nailed both/i, {
      timeout: 15_000,
    });

    await submitPlayerGuess(playerB.page, track.cleanTitle);
    await expect(playerB.page.getByText(/Solved/i).first()).toBeVisible({ timeout: 15_000 });

    // Refresh / reconnect mid-game check on Player A, Host, and Stage
    await playerA.page.reload({ waitUntil: 'networkidle' });
    await expect(playerA.page.getByTestId('player-room-header')).toBeVisible();
    await host.page.reload({ waitUntil: 'networkidle' });
    await expect(host.page.locator('#app')).toContainText(roomCode);
    await stage.page.reload({ waitUntil: 'networkidle' });
    await expect(stage.page.locator('#app')).toContainText(roomCode);

    // Finish Game explicitly via confirmation dialog and wait for finished state (no waitForTimeout)
    await host.page.getByRole('button', { name: /^End Game$/i }).click();
    await host.page.getByRole('button', { name: /Confirm End Game/i }).click();
    await expect(stage.page.locator('#app')).toContainText(/Final|Game Over|Finished|Podium/i, {
      timeout: 15_000,
    });

    // Verify Replay page renders cleanly and redacts secrets
    await playerA.page.goto(`/replay/${roomCode}`, { waitUntil: 'networkidle' });
    await expect(playerA.page.locator('#app')).toContainText(roomCode, { timeout: 15_000 });
    const replayText = await playerA.page.locator('#app').innerText();
    expect(replayText).not.toContain(playerA.playerSessionId);
    expect(replayText).not.toContain(playerB.playerSessionId);
    expect(replayText).not.toContain('/media/');

    host.health.assertClean();
    playerA.health.assertClean();
    playerB.health.assertClean();
    stage.health.assertClean();
  });
});
