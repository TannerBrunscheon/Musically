import { expect, test } from './fixtures/test';
import { uniqueSuffix } from './fixtures/auth';
import { assertDarkModeContrast } from './fixtures/health';
import { createHostRoom, joinRoomAsPlayer, readActiveTrackOnHost } from './fixtures/room';

test.describe('Room Chat & Direct-to-Host (#68)', () => {
  test('supports public chat, anti-spoiler block, private direct-to-host, host reply, and live mute toggle', async ({
    baseUrl,
    createUser,
    createGuestPage,
  }) => {
    const hostSuffix = uniqueSuffix();
    const { context: hostCtx, page: hostPage } = await createUser({
      email: `e2e-host-chat-${hostSuffix}@example.com`,
      displayName: `HostChat-${hostSuffix}`,
    });
    const stagePage = await hostCtx.newPage();

    const { context: playerACtx, page: playerAPage } = await createGuestPage();
    const { context: playerBCtx, page: playerBPage } = await createGuestPage();

    try {
      const { roomCode } = await createHostRoom({
        baseUrl,
        hostPage,
        stagePage,
        rounds: 1,
        songsPerRound: 1,
        competitionFormat: 'Solo',
      });

      await joinRoomAsPlayer({ baseUrl, playerPage: playerAPage, roomCode, displayName: 'AliceChat' });
      await joinRoomAsPlayer({ baseUrl, playerPage: playerBPage, roomCode, displayName: 'BobChat' });

      // Start Round 1 so anti-spoiler filter is active
      await hostPage.getByTestId('start-round-one-btn').click();
      await expect(playerAPage.getByTestId('player-guess-input')).toBeVisible({ timeout: 15_000 });
      const activeTrack = await readActiveTrackOnHost(hostPage);

      // Player A opens chat drawer and sends normal public message
      await playerAPage.getByTestId('player-chat-toggle-btn').click();
      await expect(playerAPage.getByTestId('player-chat-drawer')).toBeVisible();
      await assertDarkModeContrast(playerAPage, 'player chat drawer');
      await playerAPage.getByTestId('player-chat-input').fill('Good luck everyone!');
      await playerAPage.getByTestId('player-chat-send-btn').click();

      // Player B sees Alice's public message; Stage Display never shows chat
      await playerBPage.getByTestId('player-chat-toggle-btn').click();
      await expect(playerBPage.getByTestId('player-chat-messages')).toContainText('Good luck everyone!');
      await expect(stagePage.locator('body')).not.toContainText('Good luck everyone!');

      // Anti-spoiler blocks active song title
      await playerAPage.waitForTimeout(2100);
      await playerAPage.getByTestId('player-chat-input').fill(`I think it is ${activeTrack.cleanTitle}`);
      await playerAPage.getByTestId('player-chat-send-btn').click();
      await expect(playerAPage.getByTestId('player-chat-rejection')).toContainText(/spoil/i);
      await expect(playerBPage.getByTestId('player-chat-messages')).not.toContainText(activeTrack.cleanTitle);

      // Player A sends private Direct-to-Host message — Bob never sees it
      await playerAPage.getByTestId('player-chat-tab-direct').click();
      await playerAPage.getByTestId('player-chat-input').fill('Speaker is slightly quiet');
      await playerAPage.getByTestId('player-chat-send-btn').click();
      await expect(playerAPage.getByTestId('player-chat-messages')).toContainText('Speaker is slightly quiet');

      await playerBPage.getByTestId('player-chat-tab-direct').click();
      await expect(playerBPage.getByTestId('player-chat-messages')).not.toContainText('Speaker is slightly quiet');

      // Host opens Inbox, replies privately, and verifies Alice receives reply while Bob does not
      await hostPage.getByTestId('host-feed-tab-direct-inbox').click();
      await expect(hostPage.getByTestId('host-chat-panel-direct')).toContainText('Speaker is slightly quiet');
      await hostPage.getByTestId('host-chat-reply-btn').first().click();
      await hostPage.getByTestId('host-chat-reply-input').fill('Turning it up now!');
      await hostPage.getByTestId('host-chat-reply-send-btn').click();
      await expect(playerAPage.getByTestId('player-chat-messages')).toContainText('Turning it up now!');
      await expect(playerBPage.getByTestId('player-chat-messages')).not.toContainText('Turning it up now!');

      // Host toggles Global Public Chat Mute in Settings
      await hostPage.getByRole('tab', { name: /Settings/i }).click();
      await hostPage.getByTestId('settings-chat-global-mute').click();
      await hostPage.getByRole('button', { name: /Save Changes/i }).click();

      await playerAPage.getByTestId('player-chat-tab-public').click();
      await expect(playerAPage.getByTestId('player-chat-drawer')).toContainText(/muted/i);
    } finally {
      await stagePage.close();
      await playerACtx.close();
      await playerBCtx.close();
    }
  });
});
