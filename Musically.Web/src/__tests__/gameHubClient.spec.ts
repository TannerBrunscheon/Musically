import type { HubConnection } from '@microsoft/signalr';
import { HubConnectionState } from '@microsoft/signalr';
import { describe, expect, it, vi } from 'vitest';
import { GameHubClient } from '@/services/gameHubClient';
import { RoomStatus, ScoringMode } from '@/types/game';
import { DEFAULT_ROUND_DURATION_MS } from '@/utils/maskUtils';

describe('GameHubClient', () => {
  it('invokes hub methods, fires reconnected callbacks, and preserves listeners across restartConnection', async () => {
    let reconnectedHandler: ((connectionId?: string) => void) | undefined;
    const handlers = new Map<string, (...args: unknown[]) => void>();
    const invokeSpy = vi.fn(async () => ({ roomCode: 'ABCD', hostToken: 'tok-1' }));
    const startSpy = vi.fn(async () => {
      mockConn.state = HubConnectionState.Connected;
    });
    const stopSpy = vi.fn(async () => {
      mockConn.state = HubConnectionState.Disconnected;
    });

    const mockConn = {
      state: HubConnectionState.Disconnected,
      connectionId: 'conn-1',
      start: startSpy,
      stop: stopSpy,
      invoke: invokeSpy,
      on: vi.fn((name: string, fn: (...args: unknown[]) => void) => {
        handlers.set(name, fn);
      }),
      off: vi.fn((name: string) => {
        handlers.delete(name);
      }),
      onreconnected: vi.fn((cb: (connectionId?: string) => void) => {
        reconnectedHandler = cb;
      }),
      onreconnecting: vi.fn(),
      onclose: vi.fn(),
    };

    const client = new GameHubClient(() => mockConn as unknown as HubConnection);
    const snapshotSpy = vi.fn();
    const reconnectedSpy = vi.fn();

    client.on('FullStateSync', snapshotSpy);
    client.onReconnected(reconnectedSpy);

    const created = await client.host.createGameRoom('DJ Host', 10, 1, 'local', null, null, 0);
    expect('createGameRoom' in client).toBe(false);
    expect('submitGuess' in client).toBe(false);
    expect(created).toEqual({ roomCode: 'ABCD', hostToken: 'tok-1' });
    expect(invokeSpy).toHaveBeenCalledWith('CreateGameRoom', 'DJ Host', 10, 1, 'local', null, null, 0, null, null);

    reconnectedHandler?.('conn-2');
    expect(reconnectedSpy).toHaveBeenCalledWith('conn-2');

    await client.restartConnection();
    expect(stopSpy).toHaveBeenCalledTimes(1);
    expect(startSpy).toHaveBeenCalledTimes(2);

    handlers.get('FullStateSync')?.({
      roomCode: 'ABCD',
      status: RoomStatus.Playing,
      roundNumber: 1,
      totalRounds: 10,
      currentRoundId: 'round-1',
      currentTitleMask: '____',
      currentArtistMask: '______',
      elapsedMs: 1000,
      durationMs: DEFAULT_ROUND_DURATION_MS,
      hasSolvedTitle: false,
      hasSolvedArtist: false,
      callerTotalScore: 0,
      hostPlaybackProvider: null,
      hostPlaybackUri: null,
      hostStartOffsetMs: null,
      hostLastKnownAudioOffsetMs: null,
      topPlayers: [],
    });

    expect(snapshotSpy).toHaveBeenCalledTimes(1);
  });

  it('invokes createGameRoom, startNextRound, completeScoreboardReveal, getRoomScoreboards and delivers SongContextUpdated / StageSummaryUpdated', async () => {
    const invoked: Array<{ method: string; args: unknown[] }> = [];
    const handlers = new Map<string, (...args: unknown[]) => void>();
    const fakeConn = {
      state: HubConnectionState.Connected,
      connectionId: 'conn-hier',
      start: vi.fn(async () => {}),
      stop: vi.fn(async () => {}),
      on: vi.fn((event: string, fn: (...args: unknown[]) => void) => {
        handlers.set(event, fn);
      }),
      off: vi.fn((event: string) => {
        handlers.delete(event);
      }),
      onreconnected: vi.fn(),
      onreconnecting: vi.fn(),
      onclose: vi.fn(),
      invoke: vi.fn(async (method: string, ...args: unknown[]) => {
        invoked.push({ method, args });
        if (method === 'GetRoomScoreboards') {
          return { roomCode: 'ABCD', primaryLeaderboard: [], secondaryLeaderboard: [] };
        }
        return { roomCode: 'ABCD', hostToken: 'tok' };
      }),
    } as unknown as HubConnection;

    const client = new GameHubClient(() => fakeConn);
    const contextSpy = vi.fn();
    const summarySpy = vi.fn();
    const revealCompleteSpy = vi.fn();
    const optionsUpdatedSpy = vi.fn();
    client.setHandlers({
      SongContextUpdated: contextSpy,
      StageSummaryUpdated: summarySpy,
      ScoreboardRevealCompleted: revealCompleteSpy,
      RoomOptionsUpdated: optionsUpdatedSpy,
    });

    await client.host.createGameRoom('Host', 3, 5, 'local', null, null, 0);
    await client.host.startNextRound('ABCD', 'tok');
    await client.host.completeScoreboardReveal('ABCD', 'tok');
    await client.host.setStageJoinQrOverlay('ABCD', 'tok', true);
    await client.options.updateRoomOptions('ABCD', 'tok', {
      scoreboardRevealIntervalMs: 1000,
    });
    await client.player.getRoomScoreboards('ABCD');

    expect(invoked.map((x) => x.method)).toEqual([
      'CreateGameRoom',
      'StartNextRound',
      'CompleteScoreboardReveal',
      'SetStageJoinQrOverlay',
      'UpdateRoomOptions',
      'GetRoomScoreboards',
    ]);

    handlers.get('SongContextUpdated')?.({
      roundId: 'r-1',
      gameRoundNumber: 1,
      totalGameRounds: 3,
      songNumber: 2,
      effectiveSongsInRound: 5,
      roundPlaylistName: 'Demo Pack',
      scoringMode: 0,
    });
    expect(contextSpy).toHaveBeenCalledWith(
      expect.objectContaining({ gameRoundNumber: 1, songNumber: 2 }),
    );

    handlers.get('StageSummaryUpdated')?.({
      roundId: 'r-1',
      summaryKind: 0,
      status: 6,
    });
    expect(summarySpy).toHaveBeenCalledWith(
      expect.objectContaining({ summaryKind: 0, status: 6 }),
    );

    handlers.get('ScoreboardRevealCompleted')?.();
    expect(revealCompleteSpy).toHaveBeenCalledTimes(1);

    handlers.get('RoomOptionsUpdated')?.({
      scoring: {
        scoringMode: ScoringMode.Relative,
        maxSongPoints: 1000,
        minFloorPoints: 150,
        titlePointSharePercent: 50,
        decayCurve: 0,
        wrongGuessPenalty: 0,
        relativeRoundTargetPoints: 1000,
      },
      reveals: {
        maxRevealPercent: 100,
        initialSilenceSeconds: 8,
        finalRevealBufferSeconds: 4,
        revealOrder: 0,
        revealTargetMode: 0,
        showWordStructure: 0,
      },
      matching: {
        requiredTargets: 0,
        wrongGuessCooldownMs: 1000,
        maxGuessesPerSong: null,
        typoTolerance: 1,
        ignoreLeadingThe: true,
        allowAmpersandSwap: true,
        requireFeaturedArtist: false,
        stripEditionTags: true,
      },
      pacing: {
        allowPlayerPass: false,
        endSongEarlyMode: 0,
        endSongEarlyThreshold: 100,
        lockRoomAfterStart: false,
        hideLiveScoresUntilSummary: false,
        showStageSolvers: true,
        songDurationSeconds: 60,
      },
      autoAdvanceEnabled: true,
      summaryDurationMs: 6000,
      scoreboardRevealIntervalMs: 0,
    });
    expect(optionsUpdatedSpy).toHaveBeenCalledWith(
      expect.objectContaining({
        scoreboardRevealIntervalMs: 0,
      }),
    );
  });

  it('wires Stage Display and host playback control RPCs', async () => {
    const handlers = new Map<string, (...args: unknown[]) => void>();
    const invoked: Array<{ method: string; args: unknown[] }> = [];
    const fakeConn = {
      state: HubConnectionState.Connected,
      connectionId: 'conn-slice1',
      start: vi.fn(async () => {}),
      stop: vi.fn(async () => {}),
      on: vi.fn((name: string, fn: (...args: unknown[]) => void) => {
        handlers.set(name, fn);
      }),
      off: vi.fn(),
      onreconnected: vi.fn(),
      onreconnecting: vi.fn(),
      onclose: vi.fn(),
      invoke: vi.fn(async (method: string, ...args: unknown[]) => {
        invoked.push({ method, args });
        if (method === 'GetDisplayToken' || method === 'RegenerateDisplayToken') {
          return { roomCode: 'ABCD', displayToken: 'dt-new' };
        }
        if (method === 'GetDisplayPlayersPage') {
          return {
            roomCode: 'ABCD',
            totalCount: 1,
            page: 1,
            pageSize: 12,
            totalPages: 1,
            players: [],
          };
        }
        return undefined;
      }),
    } as unknown as HubConnection;

    const client = new GameHubClient(() => fakeConn);
    const metaSpy = vi.fn();
    const revokedSpy = vi.fn();
    client.setHandlers({
      HostSongMetadataUpdated: metaSpy,
      DisplayTokenRevoked: revokedSpy,
    });

    await client.host.getDisplayToken('ABCD', 'ht');
    await client.host.regenerateDisplayToken('ABCD', 'ht');
    await client.player.joinRoomAsDisplay('ABCD', 'dt-new');
    await client.player.getDisplayPlayersPage('ABCD', 'dt-new', 2, 12);
    await client.host.pausePlayback('ABCD', 'ht', 'r-1');
    await client.host.skipCurrentSong('ABCD', 'ht', 'r-1');
    await client.queue.shuffleRoundQueue('ABCD', 'ht', 1);
    await client.moderation.kickPlayer('ABCD', 'ht', 'p-1', null);

    expect(invoked.map((x) => x.method)).toEqual([
      'GetDisplayToken',
      'RegenerateDisplayToken',
      'JoinRoomAsDisplay',
      'GetDisplayPlayersPage',
      'PausePlayback',
      'SkipCurrentSong',
      'ShuffleRoundQueue',
      'KickPlayer',
    ]);

    handlers.get('HostSongMetadataUpdated')?.({ roundId: 'r-1', cleanTitle: 'Midnight Skyline' });
    expect(metaSpy).toHaveBeenCalledWith(expect.objectContaining({ cleanTitle: 'Midnight Skyline' }));
    handlers.get('DisplayTokenRevoked')?.('ABCD');
    expect(revokedSpy).toHaveBeenCalledWith('ABCD');
  });
});
