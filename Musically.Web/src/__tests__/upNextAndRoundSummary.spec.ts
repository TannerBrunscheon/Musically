import { createPinia } from 'pinia';
import { describe, expect, it } from 'vitest';
import { createSSRApp, h } from 'vue';
import { renderToString } from 'vue/server-renderer';
import { createMemoryHistory, createRouter } from 'vue-router';
import HostAdminMonitorPanel from '@/components/host/live/HostAdminMonitorPanel.vue';
import HostQueueEditorPanel from '@/components/host/queue/HostQueueEditorPanel.vue';
import PlayerSummaryPanel from '@/components/player/PlayerSummaryPanel.vue';
import { RoomStatus } from '@/types/game';

async function renderComponent(component: unknown, props: Record<string, unknown>): Promise<string> {
  const router = createRouter({
    history: createMemoryHistory(),
    routes: [{ path: '/:pathMatch(.*)*', component: { template: '<div />' } }],
  });
  const app = createSSRApp({
    render: () => h(component as never, props),
  });
  app.use(createPinia());
  app.use(router);
  return renderToString(app);
}

describe('#57 Host Up Next, ReleaseYear, Distinct RoundSummary & Inline Queue', () => {
  it('renders Artist · YYYY on Now Playing & Up Next card and omits separator when null', async () => {
    const html = await renderComponent(HostAdminMonitorPanel, {
      status: RoomStatus.SongSummary,
      gameRoundNumber: 1,
      totalRounds: 2,
      songNumber: 1,
      effectiveSongsInRound: 2,
      hasMoreSongsInRound: true,
      isFinalRound: false,
      hostActiveSong: {
        roundId: 'r-1',
        cleanTitle: 'Midnight Skyline',
        rawTitle: 'Midnight Skyline (Radio Edit)',
        artistName: 'Sample Quartet',
        albumArtUrl: null,
        providerType: 'local',
        gameRoundNumber: 1,
        songNumber: 1,
        effectiveSongsInRound: 2,
        releaseYear: 2021,
      },
      hostUpNextSong: {
        trackId: 't-2',
        cleanTitle: 'Golden Hour Drive',
        artistName: 'The Neon Pines',
        albumArtUrl: null,
        releaseYear: null,
        providerType: 'local',
        gameRoundNumber: 1,
        songNumber: 2,
        isNextRound: false,
      },
    });

    expect(html).toContain('host-song-summary-banner');
    expect(html).toContain('Sample Quartet · 2021');
    expect(html).toContain('host-up-next-card');
    expect(html).toContain('Golden Hour Drive');
    expect(html).toContain('The Neon Pines');
    expect(html).not.toContain('The Neon Pines ·');
  });

  it('renders distinct RoundSummary banner, final-round notice, and Show Final Standings button', async () => {
    const html = await renderComponent(HostAdminMonitorPanel, {
      status: RoomStatus.RoundSummary,
      gameRoundNumber: 2,
      totalRounds: 2,
      songNumber: 1,
      effectiveSongsInRound: 1,
      hasMoreSongsInRound: false,
      isFinalRound: true,
      hostUpNextSong: null,
    });

    expect(html).toContain('host-round-summary-banner');
    expect(html).toContain('Final Round Complete');
    expect(html).toContain('Show Final Standings');
  });

  it('strips duplicate final-round results board from PlayerSummaryPanel on Finished', async () => {
    const html = await renderComponent(PlayerSummaryPanel, {
      status: RoomStatus.Finished,
      gameRoundNumber: 2,
      roundNumber: 2,
      totalRounds: 2,
      songNumber: 1,
      effectiveSongsInRound: 1,
      roundSummary: null,
      primaryBoardTitle: 'Final Round Results',
      secondaryBoardTitle: 'Overall Game Final Standings',
      primaryBoardPlayers: [
        { playerId: 'p1', displayName: 'Alice', totalScore: 1000, lastSongPoints: 500, isRegistered: false },
      ],
      secondaryBoardPlayers: [
        { playerId: 'p1', displayName: 'Alice', totalScore: 2000, lastSongPoints: 500, isRegistered: false },
      ],
      callerTotalScore: 2000,
      callerRoundScore: 1000,
      hasSolvedCurrentSong: true,
      joinedDisplayName: 'Alice',
      finalRank: 1,
      roundsSolvedCount: 2,
      primaryPlacementRank: 1,
      secondaryPlacementRank: 1,
      personalOutcome: null,
    });

    expect(html).not.toContain('Final Round Results');
    expect(html).toContain('Overall Game Final Standings');
  });

  it('filters HostQueueEditorPanel to onlyGameRoundNumber in inline mode without Add Round header', async () => {
    const html = await renderComponent(HostQueueEditorPanel, {
      onlyGameRoundNumber: 2,
      queue: {
        roomCode: 'ABCD',
        currentGameRoundNumber: 1,
        currentSongNumber: 1,
        rounds: [
          {
            gameRoundNumber: 1,
            providerType: 'local',
            externalPlaylistId: null,
            playlistName: 'Round 1 Pack',
            configuredSongsCount: 1,
            effectiveSongsCount: 1,
            isCappedToPlaylist: false,
            isStarted: true,
            isCompleted: true,
            songs: [],
          },
          {
            gameRoundNumber: 2,
            providerType: 'local',
            externalPlaylistId: null,
            playlistName: 'Round 2 Pack',
            configuredSongsCount: 1,
            effectiveSongsCount: 1,
            isCappedToPlaylist: false,
            isStarted: false,
            isCompleted: false,
            songs: [],
          },
        ],
      },
    });

    expect(html).not.toContain('toggle-add-round');
    expect(html).not.toContain('Round 1 Pack');
    expect(html).toContain('Round 2 Pack');
  });
});
