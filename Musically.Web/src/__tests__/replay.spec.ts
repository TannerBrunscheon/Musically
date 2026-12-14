import { createPinia, setActivePinia } from 'pinia';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { computed, createSSRApp, defineComponent, h, shallowRef } from 'vue';
import { renderToString } from 'vue/server-renderer';
import { MemoryStorage } from '@/__tests__/helpers/memoryStorage';
import { createTestRouter } from '@/__tests__/helpers/testRouter';
import HostAdminMonitorPanel from '@/components/host/HostAdminMonitorPanel.vue';
import PlayerSummaryPanel from '@/components/player/PlayerSummaryPanel.vue';
import { REPLAY_TICK_INTERVAL_MS, useRoomReplay } from '@/composables/useRoomReplay';
import { fetchRoomReplay } from '@/services/replayApi';
import { RevealTarget, RoomStatus, ScoringMode } from '@/types/game';
import { GameTapeEventKind, type GameTapeReplayDto } from '@/types/replay';
import {
  buildReplayMarkers,
  buildReplaySegments,
  clampPlayheadMs,
  countPlayedRounds,
  deriveReplayFrame,
} from '@/utils/replayFrame';
import ReplayView from '@/views/ReplayView.vue';

function buildSampleReplay(): GameTapeReplayDto {
  const aliceId = '11111111-1111-4111-8111-111111111111';
  const bobId = '22222222-2222-4222-8222-222222222222';
  const round1Id = 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa';
  const round2Id = 'bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb';

  return {
    roomCode: 'TAPE',
    status: RoomStatus.Finished,
    scoringMode: ScoringMode.Relative,
    totalGameRounds: 10,
    playedSongsCount: 2,
    totalReplayDurationMs: 25000,
    createdAtUtc: '2026-12-14T10:00:00Z',
    finishedAtUtc: '2026-12-14T10:02:00Z',
    finalLeaderboard: [
      { playerId: bobId, displayName: 'Bob', totalScore: 1200, lastRoundPoints: 1000, isRegistered: true },
      { playerId: aliceId, displayName: 'Alice', totalScore: 950, lastRoundPoints: 450, isRegistered: false },
    ],
    rounds: [
      {
        roundId: round1Id,
        roundNumber: 1,
        gameRoundNumber: 1,
        songNumber: 1,
        cleanTitle: 'Neon Lights',
        artistName: 'Echo Club',
        albumArtUrl: null,
        durationMs: 60000,
        initialTitleMask: '____ ______',
        initialArtistMask: '____ ____',
        startedAtUtc: '2026-12-14T10:00:05Z',
        playbackStartedAtUtc: '2026-12-14T10:00:06Z',
        endedAtUtc: '2026-12-14T10:00:20Z',
        startReplayOffsetMs: 0,
        endReplayOffsetMs: 12000,
        endOfRoundLeaderboard: [
          { playerId: aliceId, displayName: 'Alice', totalScore: 500, lastRoundPoints: 500, isRegistered: false },
          { playerId: bobId, displayName: 'Bob', totalScore: 200, lastRoundPoints: 200, isRegistered: true },
        ],
      },
      {
        roundId: round2Id,
        roundNumber: 2,
        gameRoundNumber: 2,
        songNumber: 1,
        cleanTitle: 'Silver Moon',
        artistName: 'Orbit',
        albumArtUrl: 'https://cdn.example/moon.jpg',
        durationMs: 60000,
        initialTitleMask: '______ ____',
        initialArtistMask: '_____',
        startedAtUtc: '2026-12-14T10:00:25Z',
        playbackStartedAtUtc: '2026-12-14T10:00:26Z',
        endedAtUtc: '2026-12-14T10:00:38Z',
        startReplayOffsetMs: 13000,
        endReplayOffsetMs: 25000,
        endOfRoundLeaderboard: [
          { playerId: bobId, displayName: 'Bob', totalScore: 1200, lastRoundPoints: 1000, isRegistered: true },
          { playerId: aliceId, displayName: 'Alice', totalScore: 950, lastRoundPoints: 450, isRegistered: false },
        ],
      },
    ],
    events: [
      {
        sequence: 1,
        replayOffsetMs: 0,
        occurredAtUtc: '2026-12-14T10:00:05Z',
        kind: GameTapeEventKind.RoundStarted,
        roundId: round1Id,
        gameRoundNumber: 1,
        songNumber: 1,
      },
      {
        sequence: 2,
        replayOffsetMs: 1000,
        occurredAtUtc: '2026-12-14T10:00:06Z',
        kind: GameTapeEventKind.PlaybackStarted,
        roundId: round1Id,
        gameRoundNumber: 1,
        songNumber: 1,
        songElapsedMs: 0,
      },
      {
        sequence: 3,
        replayOffsetMs: 5000,
        occurredAtUtc: '2026-12-14T10:00:10Z',
        kind: GameTapeEventKind.CharRevealed,
        roundId: round1Id,
        gameRoundNumber: 1,
        songNumber: 1,
        songElapsedMs: 4000,
        reveal: { index: 0, char: 'N', target: RevealTarget.Title },
      },
      {
        sequence: 4,
        replayOffsetMs: 6000,
        occurredAtUtc: '2026-12-14T10:00:11Z',
        kind: GameTapeEventKind.PlaybackPaused,
        roundId: round1Id,
        songElapsedMs: 5000,
      },
      {
        sequence: 5,
        replayOffsetMs: 7000,
        occurredAtUtc: '2026-12-14T10:00:15Z',
        kind: GameTapeEventKind.PlaybackResumed,
        roundId: round1Id,
        songElapsedMs: 5000,
      },
      {
        sequence: 6,
        replayOffsetMs: 9000,
        occurredAtUtc: '2026-12-14T10:00:17Z',
        kind: GameTapeEventKind.PartSolved,
        roundId: round1Id,
        gameRoundNumber: 1,
        songNumber: 1,
        songElapsedMs: 7000,
        playerId: aliceId,
        playerDisplayName: 'Alice',
        solveTarget: RevealTarget.Title,
        solveTimeMs: 7000,
        pointsAwarded: 450,
        rankInRound: 1,
        leaderboard: [
          { playerId: aliceId, displayName: 'Alice', totalScore: 500, lastRoundPoints: 450, isRegistered: false },
          { playerId: bobId, displayName: 'Bob', totalScore: 0, lastRoundPoints: null, isRegistered: true },
        ],
      },
      {
        sequence: 7,
        replayOffsetMs: 12000,
        occurredAtUtc: '2026-12-14T10:00:20Z',
        kind: GameTapeEventKind.RoundCompleted,
        roundId: round1Id,
        gameRoundNumber: 1,
        songNumber: 1,
        songElapsedMs: 10000,
        nextStatus: RoomStatus.RoundSummary,
      },
      {
        sequence: 8,
        replayOffsetMs: 13000,
        occurredAtUtc: '2026-12-14T10:00:25Z',
        kind: GameTapeEventKind.RoundStarted,
        roundId: round2Id,
        gameRoundNumber: 2,
        songNumber: 1,
      },
      {
        sequence: 9,
        replayOffsetMs: 18000,
        occurredAtUtc: '2026-12-14T10:00:31Z',
        kind: GameTapeEventKind.CharRevealed,
        roundId: round2Id,
        reveal: { index: 0, char: 'O', target: RevealTarget.Artist },
      },
      {
        sequence: 10,
        replayOffsetMs: 25000,
        occurredAtUtc: '2026-12-14T10:00:38Z',
        kind: GameTapeEventKind.RoundCompleted,
        roundId: round2Id,
        gameRoundNumber: 2,
        songNumber: 1,
        nextStatus: RoomStatus.Finished,
        leaderboard: [
          { playerId: bobId, displayName: 'Bob', totalScore: 1200, lastRoundPoints: 1000, isRegistered: true },
          { playerId: aliceId, displayName: 'Alice', totalScore: 950, lastRoundPoints: 450, isRegistered: false },
        ],
      },
    ],
  };
}

describe('Game Tape Replay logic, composable & UI', () => {
  beforeEach(() => {
    setActivePinia(createPinia());
    vi.stubGlobal('localStorage', new MemoryStorage());
    vi.stubGlobal('sessionStorage', new MemoryStorage());
  });

  afterEach(() => {
    vi.useRealTimers();
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
  });

  it('derives reveal masks, pause state, feed, markers, and leaderboard swings at any scrub position', () => {
    const replay = buildSampleReplay();
    expect(clampPlayheadMs(-100, 25000)).toBe(0);
    expect(clampPlayheadMs(999999, 25000)).toBe(25000);

    // Pre-reveal at 0ms: initial mask, zero scores
    const startFrame = deriveReplayFrame(replay, 0);
    expect(startFrame.activeRound?.gameRoundNumber).toBe(1);
    expect(startFrame.titleMask).toBe('____ ______');
    expect(startFrame.leaderboard[0].totalScore).toBe(0);

    // Paused at 6s after 'N' reveal
    const pausedFrame = deriveReplayFrame(replay, 6000);
    expect(pausedFrame.titleMask).toBe('N___ ______');
    expect(pausedFrame.isPaused).toBe(true);

    // Solved at 9s: Alice leads with 500
    const solvedFrame = deriveReplayFrame(replay, 9000);
    expect(solvedFrame.isPaused).toBe(false);
    expect(solvedFrame.leaderboard[0].displayName).toBe('Alice');
    expect(solvedFrame.leaderboard[0].totalScore).toBe(500);
    expect(solvedFrame.feed[0].headline).toBe('Alice');

    // End of Round 2 at 25s: Artist revealed 'O____', completed, Bob wins 1200
    const endFrame = deriveReplayFrame(replay, 25000);
    expect(endFrame.activeRound?.gameRoundNumber).toBe(2);
    expect(endFrame.artistMask).toBe('O____');
    expect(endFrame.isRoundCompleted).toBe(true);
    expect(endFrame.leaderboard[0].displayName).toBe('Bob');

    // Only 2 distinct rounds played even though 10 were scheduled
    expect(countPlayedRounds(replay)).toBe(2);

    const segments = buildReplaySegments(replay);
    expect(segments.some((s) => s.kind === 'song' && s.label === 'R1·S1')).toBe(true);
    expect(segments.some((s) => s.kind === 'intermission')).toBe(true);

    // Markers focus on round/song endings (no individual solve guess markers)
    const markers = buildReplayMarkers(replay);
    expect(markers.some((m) => m.kind === 'round_end')).toBe(true);
    expect(markers.length).toBe(2);
  });

  it('fetches anonymous replay outcomes for 200, 409, and 404 responses', async () => {
    const sample = buildSampleReplay();
    const fetchMock = vi
      .fn()
      .mockResolvedValueOnce(new Response(JSON.stringify(sample), { status: 200 }))
      .mockResolvedValueOnce(
        new Response(JSON.stringify({ error: 'room_not_finished', status: 'Playing' }), { status: 409 }),
      )
      .mockResolvedValueOnce(
        new Response(JSON.stringify({ error: 'replay_not_available' }), { status: 404 }),
      )
      .mockResolvedValueOnce(new Response(JSON.stringify({ error: 'room_not_found' }), { status: 404 }));

    vi.stubGlobal('fetch', fetchMock);

    const ok = await fetchRoomReplay('tape');
    expect(ok.status).toBe('ok');
    expect(fetchMock).toHaveBeenCalledWith('/api/rooms/TAPE/replay', expect.any(Object));

    const conflict = await fetchRoomReplay('ACTV');
    expect(conflict.status).toBe('not_finished');

    const unavail = await fetchRoomReplay('LEGY');
    expect(unavail.status).toBe('unavailable');

    const missing = await fetchRoomReplay('NONE');
    expect(missing.status).toBe('not_found');
  });

  it('drives 1x/2x/4x playback timer and seekTo cleanly in useRoomReplay', async () => {
    vi.useFakeTimers();
    const sample = buildSampleReplay();
    vi.stubGlobal(
      'fetch',
      vi.fn().mockImplementation(async () => new Response(JSON.stringify(sample), { status: 200 })),
    );

    const code = shallowRef('TAPE');
    let comp!: ReturnType<typeof useRoomReplay>;
    const HostHarness = defineComponent({
      setup() {
        comp = useRoomReplay(computed(() => code.value), false);
        return { comp };
      },
      render: () => h('div'),
    });

    await renderToString(createSSRApp(HostHarness));
    await comp.reload();

    expect(comp.replay.value?.roomCode).toBe('TAPE');
    expect(comp.playheadMs.value).toBe(0);

    comp.setSpeed(4);
    comp.togglePlay();
    expect(comp.isPlaying.value).toBe(true);

    vi.advanceTimersByTime(REPLAY_TICK_INTERVAL_MS * 5);
    expect(comp.playheadMs.value).toBe(2000);

    comp.jumpToRound(sample.rounds[1]);
    expect(comp.playheadMs.value).toBe(13000);

    comp.seekTo(25000);
    expect(comp.isPlaying.value).toBe(false);
    expect(comp.playheadMs.value).toBe(25000);

    // Toggling play at end resets playhead to 0 and resumes
    comp.togglePlay();
    expect(comp.isPlaying.value).toBe(true);
    expect(comp.playheadMs.value).toBe(0);
    comp.stopPlayback();
  });

  it('renders ReplayView.vue and shows Watch Replay button exclusively on Finished surfaces', async () => {
    const r = createTestRouter('/replay/TAPE');
    await r.isReady();

    vi.stubGlobal(
      'fetch',
      vi.fn().mockResolvedValue(new Response(JSON.stringify(buildSampleReplay()), { status: 200 })),
    );

    const replayApp = createSSRApp({ render: () => h(ReplayView) });
    replayApp.use(createPinia());
    replayApp.use(r);
    const replayHtml = await renderToString(replayApp);
    expect(replayHtml).toContain('Game Replay');
    expect(replayHtml).not.toContain('class="badge');
    expect(replayHtml).not.toContain('>Home<');

    // Host panel: visible only when Finished
    const hostFinished = await renderToString(
      createSSRApp({
        render: () =>
          h(HostAdminMonitorPanel, {
            roomCode: 'R777',
            status: RoomStatus.Finished,
            totalRounds: 2,
          }),
      }),
    );
    expect(hostFinished).toContain('Watch Replay');
    expect(hostFinished).toContain('/replay/R777');

    const hostPlaying = await renderToString(
      createSSRApp({
        render: () =>
          h(HostAdminMonitorPanel, {
            roomCode: 'R777',
            status: RoomStatus.Playing,
            totalRounds: 2,
          }),
      }),
    );
    expect(hostPlaying).not.toContain('Watch Replay');

    // Player summary panel: visible only when Finished
    const pinia = createPinia();
    setActivePinia(pinia);
    const playerFinishedApp = createSSRApp({
      render: () =>
        h(PlayerSummaryPanel, {
          roomCode: 'P888',
          playerSessionId: '33333333-3333-4333-8333-333333333333',
          status: RoomStatus.Finished,
          gameRoundNumber: 2,
          roundNumber: 2,
          totalRounds: 2,
          songNumber: 1,
          roundSummary: null,
          personalOutcome: null,
          hasSolvedCurrentRound: true,
          callerTotalScore: 950,
          callerRoundScore: 450,
          roundsSolvedCount: 2,
          primaryPlacementRank: 1,
          secondaryPlacementRank: 1,
          finalRank: 1,
          primaryBoardTitle: 'Round Standings',
          secondaryBoardTitle: 'Final Standings',
          primaryBoardPlayers: [],
          secondaryBoardPlayers: [],
          joinedDisplayName: 'Alice',
        }),
    });
    playerFinishedApp.use(pinia);
    playerFinishedApp.use(r);
    const playerFinishedHtml = await renderToString(playerFinishedApp);
    expect(playerFinishedHtml).toContain('Watch Replay');
    expect(playerFinishedHtml).toContain('/replay/P888');

    const playerSummaryApp = createSSRApp({
      render: () =>
        h(PlayerSummaryPanel, {
          roomCode: 'P888',
          playerSessionId: '33333333-3333-4333-8333-333333333333',
          status: RoomStatus.RoundSummary,
          gameRoundNumber: 1,
          roundNumber: 1,
          totalRounds: 2,
          songNumber: 1,
          roundSummary: null,
          personalOutcome: null,
          hasSolvedCurrentRound: true,
          callerTotalScore: 500,
          callerRoundScore: 500,
          roundsSolvedCount: 1,
          primaryPlacementRank: 1,
          secondaryPlacementRank: 1,
          finalRank: null,
          primaryBoardTitle: 'Round Standings',
          secondaryBoardTitle: 'Game Standings',
          primaryBoardPlayers: [],
          secondaryBoardPlayers: [],
          joinedDisplayName: 'Alice',
        }),
    });
    playerSummaryApp.use(pinia);
    playerSummaryApp.use(r);
    const playerSummaryHtml = await renderToString(playerSummaryApp);
    expect(playerSummaryHtml).not.toContain('Watch Replay');
  });
});
