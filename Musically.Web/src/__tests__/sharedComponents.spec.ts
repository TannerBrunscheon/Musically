import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { createSSRApp, h } from 'vue';
import { renderToString } from 'vue/server-renderer';
import { MemoryStorage } from '@/__tests__/helpers/memoryStorage';
import { createAuthenticatedHostPinia } from '@/__tests__/helpers/ssrRenderHelpers';
import { createTestRouter } from '@/__tests__/helpers/testRouter';
import ChunkedLeaderboardReveal from '@/components/ChunkedLeaderboardReveal.vue';
import HostPerRoundPlaylists from '@/components/host/queue/HostPerRoundPlaylists.vue';
import HostSetupPanel from '@/components/host/setup/HostSetupPanel.vue';
import LeaderboardPanel from '@/components/LeaderboardPanel.vue';
import PaginatedLobbyRoster from '@/components/PaginatedLobbyRoster.vue';
import RevealBoard from '@/components/RevealBoard.vue';
import type { PlayerSummaryDto } from '@/types/game';

describe('RevealBoard.vue', () => {
  it('renders masked words, revealed characters, punctuation, paused, and solved states', async () => {
    const app = createSSRApp({
      render: () =>
        h(RevealBoard, {
          mask: 'B___ & __!',
          isPaused: true,
          solved: true,
        }),
    });

    const html = await renderToString(app);
    expect(html).toContain('reveal-board--paused');
    expect(html).toContain('reveal-board--solved');
    expect(html).toContain('reveal-tile--revealed');
    expect(html).toContain('reveal-tile--hidden');
    expect(html).toContain('reveal-tile--punct');
    expect(html).toContain('&amp;');
    expect(html).toContain('!');
    expect((html.match(/class="reveal-word"/g) ?? []).length).toBe(3);
  });

  it('shows placeholder text when mask is empty', async () => {
    const app = createSSRApp({
      render: () => h(RevealBoard, { mask: '' }),
    });
    const html = await renderToString(app);
    expect(html).toContain('Preparing song board...');
  });
});

describe('LeaderboardPanel.vue & shared lobby/setup components', () => {
  beforeEach(() => {
    vi.stubGlobal('localStorage', new MemoryStorage());
    vi.stubGlobal('sessionStorage', new MemoryStorage());
  });

  afterEach(() => {
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
  });

  it('renders Top-3 podium, caps entries to Top 15, shows last song points, and highlights current player', async () => {
    const players: PlayerSummaryDto[] = Array.from({ length: 18 }, (_, i) => ({
      playerId: `player-${i + 1}`,
      displayName: `Player ${i + 1}`,
      totalScore: 2000 - i * 50,
      lastSongPoints: i === 0 ? 920 : i === 2 ? 700 : null,
      isRegistered: i % 2 === 0,
    }));

    const app = createSSRApp({
      render: () =>
        h(LeaderboardPanel, {
          players,
          title: 'Final Standings',
          showPodium: true,
          showLastSongPoints: true,
          highlightDisplayName: 'Player 3',
        }),
    });

    const html = await renderToString(app);
    expect(html).toContain('1st Place');
    expect(html).toContain('2nd Place');
    expect(html).toContain('3rd Place');
    expect(html).toContain('+920');
    expect(html).toContain('+700');
    expect(html).toContain('ms-leaderboard-row--highlight');
    expect(html).toContain('Player 15');
    expect(html).not.toContain('Player 16');
  });

  it('renders PaginatedLobbyRoster with total count, global offset ranks, and page controls', async () => {
    const page2Players: PlayerSummaryDto[] = Array.from({ length: 10 }, (_, idx) => ({
      playerId: `p-${idx + 11}`,
      displayName: `Player ${idx + 11}`,
      totalScore: 0,
      lastSongPoints: null,
      isRegistered: idx % 2 === 0,
    }));

    const app = createSSRApp({
      render: () =>
        h(PaginatedLobbyRoster, {
          players: page2Players,
          totalCount: 25,
          page: 2,
          totalPages: 3,
          pageSize: 10,
        }),
    });

    const html = await renderToString(app);
    expect(html).toContain('Joined Players');
    expect(html).toContain('25');
    expect(html).toContain('2 / 3');
    expect(html).toContain('#11');
    expect(html).toContain('Player 11');
    expect(html).toContain('Player 20');
    expect(html).toContain('Previous players page');
    expect(html).toContain('Next players page');
  });

  it('uses restrained ms-choice-card buttons in HostSetupPanel and renders working per-round dropdowns in HostPerRoundPlaylists', async () => {
    const { pinia } = createAuthenticatedHostPinia();
    const r = createTestRouter('/host');
    await r.isReady();

    const setupApp = createSSRApp({
      render: () =>
        h(HostSetupPanel, {
          authDisplayName: 'DJ Host',
          errorMessage: null,
          busyAction: false,
        }),
    });
    setupApp.use(pinia);
    setupApp.use(r);
    const setupHtml = await renderToString(setupApp);
    expect(setupHtml).toContain('ms-choice-card');
    expect(setupHtml).toContain('Tonight&#39;s Show');
    expect(setupHtml).toContain('Game Rules');
    expect(setupHtml).toContain('Classic');
    expect(setupHtml).toContain('setup-preset-summary-card');
    expect(setupHtml).toContain('setup-customize-rules-btn');
    expect(setupHtml).toContain('setup-sticky-create-bar');
    expect(setupHtml).toContain('rejoin-room-collapsible');
    expect(setupHtml).not.toContain('Scoring Rollup Mode');
    expect(setupHtml).not.toContain('Stage Leaderboard Reveal Speed');
    expect(setupHtml).not.toContain('btn-outline-warning');
    expect(setupHtml).not.toContain('btn-outline-light');
    expect(setupHtml.indexOf('Create a Game Room')).toBeLessThan(
      setupHtml.indexOf('Rejoin Existing Room'),
    );

    const perRoundUnlinkedApp = createSSRApp({
      render: () =>
        h(HostPerRoundPlaylists, {
          providerType: 'local',
          perRoundOverrides: {},
          totalRoundsCount: 2,
          songsPerRoundCount: 5,
          spotifyConfigured: false,
          spotifyConnected: false,
          spotifyPlaylists: [],
        }),
    });
    const unlinkedHtml = await renderToString(perRoundUnlinkedApp);
    expect(unlinkedHtml).toContain('Round Settings');
    expect(unlinkedHtml).not.toContain('setupCustomizePerRound');
    expect(unlinkedHtml).toContain('Built-in Demo Pack');
    expect(unlinkedHtml).toContain('Round 1');
    expect(unlinkedHtml).toContain('roundSongs-1');
    expect(unlinkedHtml).not.toContain('Round 1 playlist');
    expect(unlinkedHtml).not.toContain('btn-warning');

    const perRoundLinkedApp = createSSRApp({
      render: () =>
        h(HostPerRoundPlaylists, {
          providerType: 'spotify',
          perRoundOverrides: {
            2: { providerType: 'spotify', externalPlaylistId: 'pl-2', songsPerRound: 4 },
          },
          totalRoundsCount: 2,
          songsPerRoundCount: 5,
          spotifyConfigured: true,
          spotifyConnected: true,
          spotifyPlaylists: [
            { id: 'pl-1', name: '90s Hits', trackCount: 25 },
            { id: 'pl-2', name: 'Indie Mix', trackCount: 3 },
          ],
        }),
    });
    const linkedHtml = await renderToString(perRoundLinkedApp);
    expect(linkedHtml).toContain('Select a playlist...');
    expect(linkedHtml).toContain('90s Hits (25 tracks)');
    expect(linkedHtml).toContain('Indie Mix (3 tracks)');
    expect(linkedHtml).toContain('Playlist has 3 songs; Round 2 will cap cleanly to 3 songs.');
  });

  it('renders podium slots with explicit 2-1-3 rank classes for 1, 2, and 3 players', async () => {
    const makePlayers = (count: number): PlayerSummaryDto[] =>
      Array.from({ length: count }, (_, idx) => ({
        playerId: `p-${idx + 1}`,
        displayName: `Player_${idx + 1}`,
        totalScore: (count - idx) * 100,
        lastRoundPoints: 100,
        correctGuesses: 1,
        averageSolveTimeMs: 5000,
        isConnected: true,
        isHost: false,
      }));

    const oneHtml = await renderToString(
      createSSRApp({
        render: () =>
          h(ChunkedLeaderboardReveal, {
            players: makePlayers(1),
            immediate: true,
            showPodium: true,
          }),
      }),
    );
    expect(oneHtml).toContain('podium-slot--1');
    expect(oneHtml).not.toContain('podium-slot--2');
    expect(oneHtml).not.toContain('podium-slot--3');

    const twoHtml = await renderToString(
      createSSRApp({
        render: () =>
          h(ChunkedLeaderboardReveal, {
            players: makePlayers(2),
            immediate: true,
            showPodium: true,
          }),
      }),
    );
    expect(twoHtml).toContain('podium-slot--2');
    expect(twoHtml).toContain('podium-slot--1');
    expect(twoHtml).not.toContain('podium-slot--3');

    const threeHtml = await renderToString(
      createSSRApp({
        render: () =>
          h(ChunkedLeaderboardReveal, {
            players: makePlayers(3),
            immediate: true,
            showPodium: true,
          }),
      }),
    );
    expect(threeHtml).toContain('podium-slot--2');
    expect(threeHtml).toContain('podium-slot--1');
    expect(threeHtml).toContain('podium-slot--3');
  });

  it('renders ChunkedLeaderboardReveal immediate vs animated initial state cleanly', async () => {
    const players: PlayerSummaryDto[] = Array.from({ length: 23 }, (_, idx) => ({
      playerId: `p-${idx + 1}`,
      displayName: `Player_${idx + 1}`,
      totalScore: (23 - idx) * 100,
      lastSongPoints: 100,
      isRegistered: false,
    }));

    const immediateApp = createSSRApp({
      render: () =>
        h(ChunkedLeaderboardReveal, {
          players,
          title: 'Overall Game Standings',
          immediate: true,
          showPodiumOnComplete: true,
        }),
    });
    const immediateHtml = await renderToString(immediateApp);
    expect(immediateHtml).toContain('Overall Game Standings');
    expect(immediateHtml).toContain('Player_1');
    expect(immediateHtml).toContain('Player_23');
    expect(immediateHtml).toContain('#1 Winner');
  });
});
