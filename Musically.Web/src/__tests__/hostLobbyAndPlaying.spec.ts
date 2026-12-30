import { createPinia, setActivePinia } from 'pinia';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { createSSRApp, h } from 'vue';
import { renderToString } from 'vue/server-renderer';
import App from '@/App.vue';
import { MemoryStorage } from '@/__tests__/helpers/memoryStorage';
import { renderViewWithExposed } from '@/__tests__/helpers/ssrRenderHelpers';
import { createTestRouter } from '@/__tests__/helpers/testRouter';
import { gameHubClient } from '@/services/gameHubClient';
import { type PlayerSummaryDto, RoomStatus, ScoringMode, SummaryKind } from '@/types/game';
import HostView from '@/views/HostView.vue';
import PlayerView from '@/views/PlayerView.vue';
import StageView from '@/views/StageView.vue';

describe('HostView, StageView & PlayerView live state rendering', () => {
  beforeEach(() => {
    setActivePinia(createPinia());
    vi.stubGlobal('localStorage', new MemoryStorage());
    vi.stubGlobal('sessionStorage', new MemoryStorage());
  });

  afterEach(() => {
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
  });

  it('prevents stale out-of-order getRoomPlayersPage responses from overwriting newer page selection in HostView', async () => {
    let resolvePage1!: (value: {
      roomCode: string;
      totalCount: number;
      page: number;
      pageSize: number;
      totalPages: number;
      players: PlayerSummaryDto[];
    }) => void;

    const getRoomPlayersPageSpy = vi
      .spyOn(gameHubClient.moderation, 'getRoomPlayersPage')
      .mockImplementationOnce(
        () =>
          new Promise((resolve) => {
            resolvePage1 = resolve;
          }),
      )
      .mockResolvedValueOnce({
        roomCode: 'DEMO',
        totalCount: 20,
        page: 2,
        pageSize: 12,
        totalPages: 2,
        players: [
          {
            playerId: 'p-13',
            displayName: 'Page2Player',
            totalScore: 0,
            lastSongPoints: null,
            isRegistered: false,
          },
        ],
      });

    const { exposed } = await renderViewWithExposed<{
      roomCode: { value: string | null };
      status: { value: number };
      lobbyPlayersPage: { value: PlayerSummaryDto[] };
      lobbyPage: { value: number };
      loadLobbyPlayersPage: (requestedPage?: number) => Promise<void>;
    }>(
      HostView,
      '/host',
      (inst) => {
        inst.roomCode.value = 'DEMO';
        inst.status.value = 0;
      },
      { authenticateHost: true },
    );

    const p1Promise = exposed.loadLobbyPlayersPage(1);
    const p2Promise = exposed.loadLobbyPlayersPage(2);
    await p2Promise;

    resolvePage1({
      roomCode: 'DEMO',
      totalCount: 20,
      page: 1,
      pageSize: 12,
      totalPages: 2,
      players: [
        {
          playerId: 'p-1',
          displayName: 'StalePage1Player',
          totalScore: 0,
          lastSongPoints: null,
          isRegistered: false,
        },
      ],
    });
    await p1Promise;

    expect(getRoomPlayersPageSpy).toHaveBeenCalledTimes(2);
    expect(exposed.lobbyPage.value).toBe(2);
    expect(exposed.lobbyPlayersPage.value[0]?.displayName).toBe('Page2Player');
  });

  it('renders HostView as private Host Admin Console with Stage controls, real song monitor, transport, and Live Solve Feed', async () => {
    const { html } = await renderViewWithExposed<{
      roomCode: { value: string | null };
      displayToken: { value: string | null };
      status: { value: number };
      currentTitleMask: { value: string };
      currentArtistMask: { value: string };
      hostActiveSong: { value: unknown };
      liveSolveFeed: { value: unknown[] };
    }>(
      HostView,
      '/host',
      (exposed) => {
        exposed.roomCode.value = 'DEMO';
        exposed.displayToken.value = 'stage-tok-1';
        exposed.status.value = RoomStatus.Playing;
        exposed.currentTitleMask.value = '____ ____';
        exposed.currentArtistMask.value = '______';
        exposed.hostActiveSong.value = {
          roundId: 'r-1',
          cleanTitle: 'Midnight Skyline',
          rawTitle: 'Midnight Skyline (Remastered)',
          artistName: 'Sample Quartet',
          albumArtUrl: null,
          providerType: 'local',
          gameRoundNumber: 1,
          songNumber: 1,
          effectiveSongsInRound: 5,
        };
        exposed.liveSolveFeed.value = [
          {
            id: 's-1',
            playerId: 'p-1',
            displayName: 'Alice',
            target: 'title',
            pointsAwarded: 450,
            totalScore: 450,
            solveTimeMs: 4200,
            fullySolved: false,
          },
        ];
      },
      { authenticateHost: true },
    );

    expect(html).toContain('Open Stage Display');
    expect(html).toContain('Copy Stage Link');
    expect(html).toContain('Regenerate Display Link');
    expect(html).toContain('Settings');
    expect(html).not.toContain('Managed by OS');
    expect(html).toContain('Now Playing');
    expect(html).toContain('Midnight Skyline');
    expect(html).toContain('Sample Quartet');
    expect(html).toContain('Pause');
    expect(html).toContain('Skip Song');
    expect(html).toContain('Live Solve Feed');
    expect(html).toContain('Alice');
    expect(html).toContain('Current Top Standings');
    expect(html).not.toContain('badge text-bg-');
  });

  it('renders compact dual scoreboards on HostView during SongSummary with Next Song controls', async () => {
    const songBoard: PlayerSummaryDto[] = [
      { playerId: 'p1', displayName: 'Alice', totalScore: 950, lastSongPoints: 950, isRegistered: false },
      { playerId: 'p2', displayName: 'Bob', totalScore: 700, lastSongPoints: 700, isRegistered: false },
    ];
    const roundBoard: PlayerSummaryDto[] = [
      { playerId: 'p1', displayName: 'Alice', totalScore: 1850, lastSongPoints: 950, isRegistered: false },
      { playerId: 'p2', displayName: 'Bob', totalScore: 1200, lastSongPoints: 700, isRegistered: false },
    ];

    const { html } = await renderViewWithExposed<{
      roomCode: { value: string | null };
      status: { value: number };
      gameRoundNumber: { value: number };
      songNumber: { value: number };
      effectiveSongsInRound: { value: number };
      fullScoreboards: { value: unknown };
    }>(
      HostView,
      '/host',
      (exposed) => {
        exposed.roomCode.value = 'DUAL';
        exposed.status.value = RoomStatus.SongSummary;
        exposed.gameRoundNumber.value = 1;
        exposed.songNumber.value = 1;
        exposed.effectiveSongsInRound.value = 5;
        exposed.fullScoreboards.value = {
          roomCode: 'DUAL',
          summaryKind: SummaryKind.Song,
          gameRoundNumber: 1,
          totalGameRounds: 3,
          songNumber: 1,
          effectiveSongsInRound: 5,
          scoringMode: ScoringMode.Absolute,
          primaryTitle: 'Song 1 Results',
          secondaryTitle: 'Round 1 Standings (Song 1/5)',
          primaryLeaderboard: songBoard,
          secondaryLeaderboard: roundBoard,
        };
      },
      { authenticateHost: true },
    );

    expect(html).toContain('Song 1 Results');
    expect(html).toContain('Round 1 Standings (Song 1/5)');
    expect(html).toContain('Next Song (2 / 5)');
    expect(html).toContain('Reveal All');
    expect(html).toContain('1,850 pts');
    expect(html).toContain('1,200 pts');
    expect(html).toContain('950 pts');
    expect(html).toContain('+950');
    expect(html).toContain('+700');
  });

  it('hides global navbar on /stage/:roomCode and renders StageView across Lobby, Active Play, Summary, and Revoked states', async () => {
    const pinia = createPinia();
    setActivePinia(pinia);

    const stageRouter = createTestRouter('/stage/DEMO?dt=tok-1');
    await stageRouter.isReady();
    expect(stageRouter.currentRoute.value.name).toBe('stage');
    expect(stageRouter.currentRoute.value.meta.hideNavbar).toBe(true);

    const appShell = createSSRApp({ render: () => h(App) });
    appShell.use(pinia);
    appShell.use(stageRouter);
    const shellHtml = await renderToString(appShell);
    expect(shellHtml).not.toContain('id="mainNavbar"');

    const { html: lobbyHtml } = await renderViewWithExposed<{
      roomCode: { value: string | null };
      connected: { value: boolean };
      status: { value: number };
      lobbyPlayersPage: { value: PlayerSummaryDto[] };
    }>(StageView, '/stage/DEMO?dt=tok-1', (exposed) => {
      exposed.roomCode.value = 'DEMO';
      exposed.connected.value = true;
      exposed.status.value = RoomStatus.Lobby;
      exposed.lobbyPlayersPage.value = [
        { playerId: 'p-1', displayName: 'StageGuest', totalScore: 0, lastSongPoints: null, isRegistered: false },
      ];
    });
    expect(lobbyHtml).toContain('DEMO');
    expect(lobbyHtml).toContain('StageGuest');
    expect(lobbyHtml).not.toContain('Enable Audio');
    expect(lobbyHtml).not.toContain('Regenerate Display Link');

    const { html: playHtml } = await renderViewWithExposed<{
      roomCode: { value: string | null };
      connected: { value: boolean };
      status: { value: number };
      currentTitleMask: { value: string };
      currentArtistMask: { value: string };
    }>(StageView, '/stage/DEMO?dt=tok-1', (exposed) => {
      exposed.roomCode.value = 'DEMO';
      exposed.connected.value = true;
      exposed.status.value = RoomStatus.Playing;
      exposed.currentTitleMask.value = 'M_______ S______';
      exposed.currentArtistMask.value = 'S_____ Q______';
    });
    expect(playHtml).toContain('Stage song title reveal board');
    expect(playHtml).toContain('Stage artist reveal board');
    expect(playHtml).toContain('data-testid="stage-beat-meter"');
    expect(playHtml).not.toContain('Live Solve Feed');
    expect(playHtml).not.toContain('Top Standings');
    expect(playHtml).not.toContain('Skip Song');

    const { html: summaryHtml } = await renderViewWithExposed<{
      roomCode: { value: string | null };
      connected: { value: boolean };
      status: { value: number };
      fullScoreboards: { value: unknown };
    }>(StageView, '/stage/DUAL?dt=tok-1', (exposed) => {
      exposed.roomCode.value = 'DUAL';
      exposed.connected.value = true;
      exposed.status.value = RoomStatus.SongSummary;
      exposed.fullScoreboards.value = {
        roomCode: 'DUAL',
        summaryKind: SummaryKind.Song,
        gameRoundNumber: 1,
        totalGameRounds: 3,
        songNumber: 1,
        effectiveSongsInRound: 5,
        scoringMode: ScoringMode.Absolute,
        primaryTitle: 'Song 1 Results',
        secondaryTitle: 'Round 1 Standings (Song 1/5)',
        primaryLeaderboard: [
          { playerId: 'p1', displayName: 'Alice', totalScore: 950, lastSongPoints: 950, isRegistered: false },
          { playerId: 'p2', displayName: 'Bob', totalScore: 700, lastSongPoints: 700, isRegistered: false },
        ],
        secondaryLeaderboard: [
          { playerId: 'p1', displayName: 'Alice', totalScore: 1850, lastSongPoints: 950, isRegistered: false },
          { playerId: 'p2', displayName: 'Bob', totalScore: 1200, lastSongPoints: 700, isRegistered: false },
        ],
      };
    });
    expect(summaryHtml).toContain('Song 1 Results');
    expect(summaryHtml).toContain('Bob');
    expect(summaryHtml).not.toContain('Revealing');
    expect(summaryHtml).not.toContain('Reveal All');
    expect(summaryHtml).not.toContain('Full Board Revealed');
    expect(summaryHtml).not.toContain('1.5s');
    expect(summaryHtml).not.toContain('Next Song');
    expect(summaryHtml).not.toContain('Finish Game');

    const { html: revealedStageHtml } = await renderViewWithExposed<{
      roomCode: { value: string | null };
      connected: { value: boolean };
      status: { value: RoomStatus };
      scoreboardRevealed: { value: boolean };
      fullScoreboards: { value: unknown };
    }>(StageView, '/stage/DEMO?dt=tok-1', (exposed) => {
      exposed.roomCode.value = 'DEMO';
      exposed.connected.value = true;
      exposed.status.value = RoomStatus.RoundSummary;
      exposed.scoreboardRevealed.value = true;
      exposed.fullScoreboards.value = {
        roomCode: 'DEMO',
        summaryKind: SummaryKind.Round,
        gameRoundNumber: 1,
        totalGameRounds: 3,
        songNumber: 5,
        effectiveSongsInRound: 5,
        scoringMode: ScoringMode.Relative,
        primaryTitle: 'Round 1 Results',
        secondaryTitle: 'Overall Game Standings',
        primaryLeaderboard: [
          { playerId: 'p1', displayName: 'Alice', totalScore: 1000, lastSongPoints: 1000, isRegistered: false },
          { playerId: 'p2', displayName: 'Bob', totalScore: 700, lastSongPoints: 700, isRegistered: false },
        ],
        secondaryLeaderboard: [
          { playerId: 'p1', displayName: 'Alice', totalScore: 1850, lastSongPoints: 1000, isRegistered: false },
          { playerId: 'p2', displayName: 'Bob', totalScore: 1200, lastSongPoints: 700, isRegistered: false },
        ],
      };
    });
    expect(revealedStageHtml).toContain('Alice');
    expect(revealedStageHtml).toContain('Bob');
    expect(revealedStageHtml).not.toContain('Reveal All');

    const { html: revokedHtml } = await renderViewWithExposed<{
      revoked: { value: boolean };
    }>(StageView, '/stage/DEMO?dt=tok-1', (exposed) => {
      exposed.revoked.value = true;
    });
    expect(revokedHtml).toContain('Stage Display Link Revoked');
  });

  it('renders PlayerView immediate dual scoreboards during SongSummary and RoundSummary with no reveal delay', async () => {
    const songBoard: PlayerSummaryDto[] = Array.from({ length: 18 }, (_, idx) => ({
      playerId: `sp-${idx + 1}`,
      displayName: `SongPlayer_${idx + 1}`,
      totalScore: (18 - idx) * 50,
      lastSongPoints: (18 - idx) * 50,
      isRegistered: false,
    }));
    const roundBoard: PlayerSummaryDto[] = Array.from({ length: 18 }, (_, idx) => ({
      playerId: `rp-${idx + 1}`,
      displayName: `SongPlayer_${idx + 1}`,
      totalScore: (18 - idx) * 100,
      lastSongPoints: (18 - idx) * 50,
      isRegistered: false,
    }));

    const getScoreboardsSpy = vi.spyOn(gameHubClient.player, 'getRoomScoreboards').mockResolvedValue({
      roomCode: 'DUAL',
      summaryKind: SummaryKind.Song,
      gameRoundNumber: 1,
      totalGameRounds: 3,
      songNumber: 2,
      effectiveSongsInRound: 5,
      scoringMode: ScoringMode.Absolute,
      primaryTitle: 'Song 2 Results',
      secondaryTitle: 'Round 1 Standings (Song 2/5)',
      primaryLeaderboard: songBoard,
      secondaryLeaderboard: roundBoard,
    });

    const { html } = await renderViewWithExposed<{
      joinedRoomCode: { value: string | null };
      joinedDisplayName: { value: string };
      status: { value: number };
      gameRoundNumber: { value: number };
      songNumber: { value: number };
      effectiveSongsInRound: { value: number };
      fullScoreboards: { value: unknown };
    }>(PlayerView, '/play/DUAL', (exposed) => {
      exposed.joinedRoomCode.value = 'DUAL';
      exposed.joinedDisplayName.value = 'SongPlayer_18';
      exposed.status.value = RoomStatus.SongSummary;
      exposed.gameRoundNumber.value = 1;
      exposed.songNumber.value = 2;
      exposed.effectiveSongsInRound.value = 5;
      exposed.fullScoreboards.value = {
        roomCode: 'DUAL',
        summaryKind: SummaryKind.Song,
        gameRoundNumber: 1,
        totalGameRounds: 3,
        songNumber: 2,
        effectiveSongsInRound: 5,
        scoringMode: ScoringMode.Absolute,
        primaryTitle: 'Song 2 Results',
        secondaryTitle: 'Round 1 Standings (Song 2/5)',
        primaryLeaderboard: songBoard,
        secondaryLeaderboard: roundBoard,
      };
    });

    expect(html).toContain('Song 2 Results');
    expect(html).toContain('Round 1 Standings (Song 2/5)');
    expect(html).toContain('SongPlayer_1');
    expect(html).toContain('SongPlayer_18');
    expect(html).toContain('#18');
    expect(getScoreboardsSpy).not.toHaveBeenCalled();
  });

  it('StageView renders full leaderboard rows immediately when scoreboardRevealIntervalMs is 0 (Instant)', async () => {
    const players: PlayerSummaryDto[] = Array.from({ length: 8 }, (_, idx) => ({
      playerId: `p-${idx + 1}`,
      displayName: `InstantPlayer_${idx + 1}`,
      totalScore: (8 - idx) * 100,
      lastSongPoints: 100,
      isRegistered: false,
    }));

    const { html } = await renderViewWithExposed<{
      roomCode: { value: string | null };
      connected: { value: boolean };
      status: { value: RoomStatus };
      scoreboardRevealed: { value: boolean };
      scoreboardRevealIntervalMs: { value: number };
      fullScoreboards: { value: unknown };
    }>(StageView, '/stage/STG0?dt=tok', (exposed) => {
      exposed.roomCode.value = 'STG0';
      exposed.connected.value = true;
      exposed.status.value = RoomStatus.SongSummary;
      exposed.scoreboardRevealed.value = false;
      exposed.scoreboardRevealIntervalMs.value = 0;
      exposed.fullScoreboards.value = {
        roomCode: 'STG0',
        summaryKind: SummaryKind.Song,
        gameRoundNumber: 1,
        totalGameRounds: 3,
        songNumber: 1,
        effectiveSongsInRound: 5,
        scoringMode: ScoringMode.Absolute,
        primaryTitle: 'Song Results',
        secondaryTitle: 'Overall Standings',
        primaryLeaderboard: players,
        secondaryLeaderboard: players,
      };
    });

    expect(html).toContain('InstantPlayer_1');
    expect(html).toContain('InstantPlayer_8');
  });
});
