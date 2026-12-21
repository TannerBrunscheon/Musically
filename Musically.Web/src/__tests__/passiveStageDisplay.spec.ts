import { createSSRApp, h } from 'vue';
import { renderToString } from 'vue/server-renderer';
import { describe, expect, it } from 'vitest';
import ChunkedLeaderboardReveal from '@/components/ChunkedLeaderboardReveal.vue';
import HostLobbyPanel from '@/components/host/HostLobbyPanel.vue';
import StageJoinQrOverlay from '@/components/stage/StageJoinQrOverlay.vue';
import type { PlayerSummaryDto } from '@/types/game';

function makePlayers(count: number): PlayerSummaryDto[] {
  return Array.from({ length: count }, (_, idx) => ({
    playerId: `p-${idx + 1}`,
    displayName: `Player ${idx + 1}`,
    totalScore: (count - idx) * 100,
    lastSongPoints: 100,
    solvedTitle: true,
    solvedArtist: true,
  }));
}

describe('passive Stage Display & Host #49 components', () => {
  it('ChunkedLeaderboardReveal renders only up to revealedStepIndex when non-immediate', async () => {
    const players = makePlayers(7); // 7 players -> steps: [#6-#7], #5, #4, #3, #2, #1 (6 total)
    const appStep1 = createSSRApp({
      render: () =>
        h(ChunkedLeaderboardReveal, {
          players,
          revealedStepIndex: 1,
          immediate: false,
          showPodiumOnComplete: true,
        }),
    });
    const htmlStep1 = await renderToString(appStep1);
    expect(htmlStep1).toContain('Player 6');
    expect(htmlStep1).toContain('Player 7');
    expect(htmlStep1).not.toContain('Player 1');
    expect(htmlStep1).not.toContain('#1 Winner');

    const appComplete = createSSRApp({
      render: () =>
        h(ChunkedLeaderboardReveal, {
          players,
          revealedStepIndex: 6,
          immediate: false,
          showPodiumOnComplete: true,
        }),
    });
    const htmlComplete = await renderToString(appComplete);
    expect(htmlComplete).toContain('Player 1');
    expect(htmlComplete).toContain('#1 Winner');
  });

  it('StageJoinQrOverlay renders room code and join instructions', async () => {
    const app = createSSRApp({
      render: () =>
        h(StageJoinQrOverlay, {
          roomCode: 'ABCD',
          joinUrl: 'https://musically.test/play/ABCD',
        }),
    });
    const html = await renderToString(app);
    expect(html).toContain('stage-join-qr-overlay');
    expect(html).toContain('ABCD');
    expect(html).toContain('/play/ABCD');
  });

  it('HostLobbyPanel disables Start Round 1 with warning when no Stage Display is connected', async () => {
    const appDisconnected = createSSRApp({
      render: () =>
        h(HostLobbyPanel, {
          roomCode: 'ABCD',
          joinUrl: 'https://musically.test/play/ABCD',
          displayConnectionCount: 0,
        }),
    });
    const htmlDisconnected = await renderToString(appDisconnected);
    expect(htmlDisconnected).toContain('stage-required-alert');
    expect(htmlDisconnected).toContain('Open the');

    const appConnected = createSSRApp({
      render: () =>
        h(HostLobbyPanel, {
          roomCode: 'ABCD',
          joinUrl: 'https://musically.test/play/ABCD',
          displayConnectionCount: 1,
        }),
    });
    const htmlConnected = await renderToString(appConnected);
    expect(htmlConnected).not.toContain('stage-required-alert');
  });
});
