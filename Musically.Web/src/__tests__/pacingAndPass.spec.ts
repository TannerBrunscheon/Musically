import { createPinia } from 'pinia';
import { describe, expect, it } from 'vitest';
import { createSSRApp, h } from 'vue';
import { createMemoryHistory, createRouter } from 'vue-router';
import { renderToString } from 'vue/server-renderer';
import PlayerPlayingPanel from '@/components/player/PlayerPlayingPanel.vue';
import PlayerSummaryPanel from '@/components/player/PlayerSummaryPanel.vue';
import { RoomStatus } from '@/types/game';

describe('Slice 5 pacing, pass button, and hidden standings', () => {
  it('renders Give Up button only when allowPlayerPass is enabled', async () => {
    const baseProps = {
      joinedRoomCode: 'TEST',
      currentRoundId: 'r1',
      playerSessionId: 'p1',
      status: RoomStatus.Playing,
      timeRemainingMs: 25000,
      progressPercent: 20,
      currentTitleMask: '_____',
      currentArtistMask: '____',
      hasSolvedTitle: false,
      hasSolvedArtist: false,
      hasSolvedCurrentSong: false,
      personalOutcome: null,
    };

    const hiddenHtml = await renderToString(
      createSSRApp({ render: () => h(PlayerPlayingPanel, { ...baseProps, allowPlayerPass: false }) }),
    );
    expect(hiddenHtml).not.toContain('data-testid="player-pass-button"');

    const visibleHtml = await renderToString(
      createSSRApp({ render: () => h(PlayerPlayingPanel, { ...baseProps, allowPlayerPass: true }) }),
    );
    expect(visibleHtml).toContain('data-testid="player-pass-button"');
    expect(visibleHtml).toContain('Give Up');

    const passedHtml = await renderToString(
      createSSRApp({
        render: () =>
          h(PlayerPlayingPanel, {
            ...baseProps,
            hasSolvedTitle: true,
            hasPassedCurrentSong: true,
            allowPlayerPass: true,
            personalOutcome: {
              roundId: 'r1',
              titleSolve: { pointsAwarded: 500, rankInRound: 1 },
              artistSolve: null,
              pointsAwarded: 500,
              totalScore: 500,
              rankInRound: 1,
              fullySolved: false,
            },
          }),
      }),
    );
    expect(passedHtml).toContain('data-testid="player-passed-banner"');
    expect(passedHtml).toContain('+500 pts');
    expect(passedHtml).not.toContain('data-testid="player-pass-button"');
  });

  it('hides standings on SongSummary when hideLiveScoresUntilSummary is true, reveals on RoundSummary', async () => {
    const router = createRouter({
      history: createMemoryHistory(),
      routes: [{ path: '/play/:roomCode?', name: 'play', component: { template: '<div />' } }],
    });
    await router.push('/play/TEST');
    await router.isReady();

    const baseProps = {
      roomCode: 'TEST',
      playerSessionId: 'p1',
      gameRoundNumber: 1,
      roundNumber: 1,
      totalRounds: 2,
      songNumber: 1,
      roundSummary: { title: 'Night Drive', artist: 'Synth Band', albumArtUrl: null },
      personalOutcome: null,
      hasSolvedCurrentSong: false,
      callerTotalScore: 500,
      callerRoundScore: 500,
      roundsSolvedCount: 1,
      primaryPlacementRank: 1,
      secondaryPlacementRank: 1,
      finalRank: null,
      primaryBoardTitle: 'Song Standings',
      secondaryBoardTitle: 'Round Standings',
      primaryBoardPlayers: [],
      secondaryBoardPlayers: [],
      joinedDisplayName: 'Alice',
      hideLiveScoresUntilSummary: true,
    };

    const songApp = createSSRApp({
      render: () => h(PlayerSummaryPanel, { ...baseProps, status: RoomStatus.SongSummary }),
    });
    songApp.use(createPinia());
    songApp.use(router);
    const songHtml = await renderToString(songApp);
    expect(songHtml).toContain('data-testid="player-hidden-standings-notice"');

    const roundApp = createSSRApp({
      render: () => h(PlayerSummaryPanel, { ...baseProps, status: RoomStatus.RoundSummary }),
    });
    roundApp.use(createPinia());
    roundApp.use(router);
    const roundHtml = await renderToString(roundApp);
    expect(roundHtml).not.toContain('data-testid="player-hidden-standings-notice"');
  });
});
