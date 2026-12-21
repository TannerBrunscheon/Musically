import { expect, test, uniqueSuffix } from './fixtures/test';
import {
  createHostRoom,
  joinRoomAsPlayer,
  readActiveTrackOnHost,
  submitPlayerGuess,
} from './fixtures/room';

test.describe('Teams Mode, nested leaderboards & non-host privacy', () => {
  test('multiple teams + solo entry verify nested leaderboards and privacy scrubbing', async ({
    createUser,
    createGuestPage,
  }) => {
    const suffix = uniqueSuffix();
    const host = await createUser({ displayName: `HostT-${suffix}`, isAdmin: true });
    const p1 = await createUser({ displayName: `T1A-${suffix}` });
    const p2 = await createUser({ displayName: `T1B-${suffix}` });
    const solo = await createUser({ displayName: `Solo-${suffix}` });
    const stage = await createGuestPage();

    const { roomCode, stageUrl } = await createHostRoom(host.page, {
      totalRounds: 1,
      songsPerRound: 2,
      teamsMode: true,
      eventTitle: `E2E Team Night ${suffix}`,
    });

    await stage.page.goto(stageUrl, { waitUntil: 'networkidle' });
    await expect(stage.page.locator('#app')).toContainText(roomCode);

    await joinRoomAsPlayer(p1.page, roomCode, `T1A-${suffix}`);
    await joinRoomAsPlayer(p2.page, roomCode, `T1B-${suffix}`);
    await joinRoomAsPlayer(solo.page, roomCode, `Solo-${suffix}`);

    const teamName = `TeamOne-${suffix}`;
    await p1.page.getByTestId('create-team-name-input').fill(teamName);
    await p1.page.getByTestId('create-team-btn').click();
    const teamCodeEl = p1.page.getByTestId('my-team-code');
    await expect(teamCodeEl).toBeVisible({ timeout: 15_000 });
    const teamCode = (await teamCodeEl.innerText()).trim();

    await p2.page.getByTestId('join-team-code-input').fill(teamCode);
    await p2.page.getByTestId('join-team-btn').click();
    await expect(p2.page.getByTestId('my-team-code')).toContainText(teamCode, { timeout: 15_000 });

    const startBtn = host.page.getByTestId('start-round-one-btn');
    await expect(startBtn).toBeEnabled({ timeout: 15_000 });
    await startBtn.click();

    const track = await readActiveTrackOnHost(host.page);
    await submitPlayerGuess(p1.page, track.cleanTitle);
    await submitPlayerGuess(p1.page, track.artistName);
    await submitPlayerGuess(solo.page, track.cleanTitle);

    await expect(host.page.locator('#app')).toContainText(teamName, { timeout: 15_000 });
    await expect(host.page.locator('#app')).toContainText(`Solo-${suffix}`, { timeout: 15_000 });

    const playerText = await p1.page.locator('#app').innerText();
    const stageText = await stage.page.locator('#app').innerText();
    expect(playerText).not.toContain(p1.playerSessionId);
    expect(playerText).not.toContain(p2.playerSessionId);
    expect(playerText).not.toContain('/media/');
    expect(stageText).not.toContain(p1.playerSessionId);
    expect(stageText).not.toContain('/media/');

    host.health.assertClean();
    p1.health.assertClean();
    p2.health.assertClean();
    solo.health.assertClean();
    stage.health.assertClean();
  });
});
