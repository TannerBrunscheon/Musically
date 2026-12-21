import { createSSRApp, h } from 'vue';
import { renderToString } from 'vue/server-renderer';
import { describe, expect, it } from 'vitest';
import ChunkedLeaderboardReveal from '@/components/ChunkedLeaderboardReveal.vue';
import HostLobbyPanel from '@/components/host/live/HostLobbyPanel.vue';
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
  it('ChunkedLeaderboardReveal renders 2-1-3 podium order and reveals 3 -> 2 -> 1 progressively', async () => {
    const players = makePlayers(7); // 7 players -> steps: [#4-#7], #3, #2, #1 (4 total)
    const appStep1 = createSSRApp({
      render: () =>
        h(ChunkedLeaderboardReveal, {
          players,
          revealedStepIndex: 1,
          immediate: false,
          showPodium: true,
        }),
    });
    const htmlStep1 = await renderToString(appStep1);
    expect(htmlStep1).toContain('Player 4');
    expect(htmlStep1).toContain('Player 7');
    expect(htmlStep1).not.toContain('Player 3');
    expect(htmlStep1).not.toContain('Player 2');
    expect(htmlStep1).not.toContain('Player 1');

    // Verify DOM visual order is 2 - 1 - 3
    const idx2 = htmlStep1.indexOf('data-testid="podium-slot-2"');
    const idx1 = htmlStep1.indexOf('data-testid="podium-slot-1"');
    const idx3 = htmlStep1.indexOf('data-testid="podium-slot-3"');
    expect(idx2).toBeGreaterThan(-1);
    expect(idx2).toBeLessThan(idx1);
    expect(idx1).toBeLessThan(idx3);

    const appStep2 = createSSRApp({
      render: () =>
        h(ChunkedLeaderboardReveal, {
          players,
          revealedStepIndex: 2,
          immediate: false,
          showPodium: true,
        }),
    });
    const htmlStep2 = await renderToString(appStep2);
    expect(htmlStep2).toContain('Player 3');
    expect(htmlStep2).not.toContain('Player 2');
    expect(htmlStep2).not.toContain('Player 1');

    const appComplete = createSSRApp({
      render: () =>
        h(ChunkedLeaderboardReveal, {
          players,
          revealedStepIndex: 4,
          immediate: false,
          showPodium: true,
        }),
    });
    const htmlComplete = await renderToString(appComplete);
    expect(htmlComplete).toContain('Player 1');
    expect(htmlComplete).toContain('Player 2');
    expect(htmlComplete).toContain('Player 3');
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
