import {
  HttpTransportType,
  HubConnection,
  HubConnectionBuilder,
  HubConnectionState,
  LogLevel,
} from '@microsoft/signalr';
import type {
  CharRevealDto,
  CreateRoomResultDto,
  DisplayTokenResultDto,
  HostActiveSongDto,
  ModerationPlayerDto,
  ModerationRosterPageDto,
  MusicProviderType,
  PlaylistTrackOptionDto,
  PlayerSummaryDto,
  RoomOptionsDto,
  RoomPlayersPageDto,
  RoomQueueDto,
  RoomScoreboardsDto,
  RoomSyncSnapshotDto,
  RoundConfigInputDto,
  ScoringMode,
  SongContextDto,
  SummaryDetailsDto,
  UpdateRoomOptionsInputDto,
} from '@/types/game';
import {
  DEFAULT_GAME_ROUNDS,
  DEFAULT_SONGS_PER_ROUND,
  DEFAULT_SUMMARY_DURATION_MS,
  DEFAULT_TOTAL_ROUNDS,
} from '@/utils/maskUtils';

export const GAME_HUB_URL = '/hubs/game';
export const GAME_HUB_RECONNECT_DELAYS_MS = [0, 1000, 2000, 5000, 10000];

export interface GameClientEvents {
  LoadTrack: (
    roundId: string,
    providerType: string,
    playbackUri: string,
    startOffsetMs: number,
    durationMs: number,
  ) => void;
  PlayerSolvedNotification: (
    playerId: string,
    displayName: string,
    target: string,
    pointsAwarded: number,
    totalScore: number,
    solveTimeMs: number,
    fullySolved: boolean,
  ) => void;
  RoomRosterUpdated: (activePlayerCount: number, topPlayers: PlayerSummaryDto[]) => void;
  HostSongMetadataUpdated: (song: HostActiveSongDto) => void;
  RoomQueueUpdated: (queue: RoomQueueDto) => void;
  RoundStarted: (
    roundId: string,
    roundNumber: number,
    totalRounds: number,
    initialTitleMask: string,
    initialArtistMask: string,
    durationMs: number,
  ) => void;
  SongContextUpdated: (context: SongContextDto) => void;
  RevealCharacters: (roundId: string, reveals: CharRevealDto[]) => void;
  RoundPaused: (roundId: string, elapsedMs: number) => void;
  RoundResumed: (roundId: string, elapsedMs: number) => void;
  RoundEnded: (
    roundId: string,
    title: string,
    artist: string,
    albumArtUrl: string | null,
    leaderboard: PlayerSummaryDto[],
  ) => void;
  StageSummaryUpdated: (summary: SummaryDetailsDto) => void;
  StandingsUpdated: (
    summary: SummaryDetailsDto | null,
    topPlayers: PlayerSummaryDto[],
  ) => void;
  ScoreboardRevealCompleted: () => void;
  RoomOptionsUpdated: (options: RoomOptionsDto) => void;
  GameEnded: (totalRounds: number, finalLeaderboard: PlayerSummaryDto[]) => void;
  GuessAccepted: (
    roundId: string,
    target: string,
    pointsAwarded: number,
    totalScore: number,
    rankInRound: number,
    fullySolved: boolean,
  ) => void;
  GuessRejected: (roundId: string, reason: string, cooldownMs: number) => void;
  FullStateSync: (snapshot: RoomSyncSnapshotDto) => void;
  KickedFromRoom: (roomCode: string, reason: string) => void;
  DisplayTokenRevoked: (roomCode: string) => void;
}

export type GameClientEventName = keyof GameClientEvents;
export type ReconnectedCallback = (connectionId?: string) => Promise<void> | void;
export type ReconnectingCallback = (error?: Error) => void;
export type ClosedCallback = (error?: Error) => void;

const SERVER_EVENT_NAMES: readonly GameClientEventName[] = [
  'LoadTrack',
  'PlayerSolvedNotification',
  'RoomRosterUpdated',
  'HostSongMetadataUpdated',
  'RoomQueueUpdated',
  'RoundStarted',
  'SongContextUpdated',
  'RevealCharacters',
  'RoundPaused',
  'RoundResumed',
  'RoundEnded',
  'StageSummaryUpdated',
  'StandingsUpdated',
  'ScoreboardRevealCompleted',
  'RoomOptionsUpdated',
  'GameEnded',
  'GuessAccepted',
  'GuessRejected',
  'FullStateSync',
  'KickedFromRoom',
  'DisplayTokenRevoked',
];

export function createPinnedGameHubConnection(): HubConnection {
  return new HubConnectionBuilder()
    .withUrl(GAME_HUB_URL, {
      skipNegotiation: true,
      transport: HttpTransportType.WebSockets,
    })
    .withAutomaticReconnect([...GAME_HUB_RECONNECT_DELAYS_MS])
    .configureLogging(LogLevel.Information)
    .build();
}

export class GameHubClient {
  private readonly connectionFactory: () => HubConnection;
  private connection: HubConnection | null = null;
  private startPromise: Promise<void> | null = null;

  private readonly eventListeners = new Map<
    GameClientEventName,
    Set<(...args: unknown[]) => void>
  >();
  private readonly reconnectedCallbacks = new Set<ReconnectedCallback>();
  private readonly reconnectingCallbacks = new Set<ReconnectingCallback>();
  private readonly closedCallbacks = new Set<ClosedCallback>();

  constructor(connectionFactory: () => HubConnection = createPinnedGameHubConnection) {
    this.connectionFactory = connectionFactory;
  }

  get state(): HubConnectionState {
    return this.connection?.state ?? HubConnectionState.Disconnected;
  }

  get connectionId(): string | null {
    return this.connection?.connectionId ?? null;
  }

  on<K extends GameClientEventName>(eventName: K, handler: GameClientEvents[K]): () => void {
    let listeners = this.eventListeners.get(eventName);
    if (!listeners) {
      listeners = new Set();
      this.eventListeners.set(eventName, listeners);
    }

    const wrapped = handler as (...args: unknown[]) => void;
    listeners.add(wrapped);

    return () => {
      listeners?.delete(wrapped);
    };
  }

  setHandlers(handlers: Partial<GameClientEvents>): () => void {
    const unsubscribers: Array<() => void> = [];
    for (const eventName of SERVER_EVENT_NAMES) {
      const handler = handlers[eventName];
      if (handler) {
        unsubscribers.push(this.on(eventName, handler as GameClientEvents[typeof eventName]));
      }
    }

    return () => {
      for (const unsubscribe of unsubscribers) {
        unsubscribe();
      }
    };
  }

  onReconnected(callback: ReconnectedCallback): () => void {
    this.reconnectedCallbacks.add(callback);
    return () => {
      this.reconnectedCallbacks.delete(callback);
    };
  }

  onReconnecting(callback: ReconnectingCallback): () => void {
    this.reconnectingCallbacks.add(callback);
    return () => {
      this.reconnectingCallbacks.delete(callback);
    };
  }

  onClose(callback: ClosedCallback): () => void {
    this.closedCallbacks.add(callback);
    return () => {
      this.closedCallbacks.delete(callback);
    };
  }

  async ensureConnected(): Promise<void> {
    const conn = this.getOrCreateConnection();
    if (conn.state === HubConnectionState.Connected) {
      return;
    }

    if (this.startPromise) {
      return this.startPromise;
    }

    if (conn.state !== HubConnectionState.Disconnected) {
      return;
    }

    this.startPromise = conn.start().finally(() => {
      this.startPromise = null;
    });
    return this.startPromise;
  }

  async stop(): Promise<void> {
    const conn = this.connection;
    this.startPromise = null;
    if (!conn) {
      return;
    }

    this.detachListeners(conn);
    this.connection = null;

    if (conn.state !== HubConnectionState.Disconnected) {
      await conn.stop();
    }
  }

  /**
   * Tears down the active WebSocket connection and opens a fresh one so updated
   * `HttpOnly` auth cookies are applied cleanly on the next WebSocket upgrade handshake.
   */
  async restartConnection(): Promise<void> {
    await this.stop();
    await this.ensureConnected();
  }

  async createRoom(
    hostName: string,
    totalRounds = DEFAULT_TOTAL_ROUNDS,
    providerType: MusicProviderType = 'local',
    externalPlaylistId: string | null = null,
  ): Promise<CreateRoomResultDto> {
    await this.ensureConnected();
    return this.requireConnection().invoke<CreateRoomResultDto>(
      'CreateRoom',
      hostName,
      totalRounds,
      providerType,
      externalPlaylistId,
    );
  }

  async createGameRoom(
    hostName: string,
    totalRounds = DEFAULT_GAME_ROUNDS,
    songsPerRound = DEFAULT_SONGS_PER_ROUND,
    providerType: MusicProviderType = 'local',
    externalPlaylistId: string | null = null,
    roundConfigs: RoundConfigInputDto[] | null = null,
    scoringMode: ScoringMode = 0,
  ): Promise<CreateRoomResultDto> {
    await this.ensureConnected();
    return this.requireConnection().invoke<CreateRoomResultDto>(
      'CreateGameRoom',
      hostName,
      totalRounds,
      songsPerRound,
      providerType,
      externalPlaylistId,
      roundConfigs,
      scoringMode,
    );
  }

  async joinRoomAsHost(roomCode: string, hostToken: string): Promise<void> {
    await this.ensureConnected();
    await this.requireConnection().invoke('JoinRoomAsHost', roomCode, hostToken);
  }

  async recoverHostToken(roomCode: string): Promise<CreateRoomResultDto> {
    await this.ensureConnected();
    return this.requireConnection().invoke<CreateRoomResultDto>('RecoverHostToken', roomCode);
  }

  async getDisplayToken(roomCode: string, hostToken: string): Promise<DisplayTokenResultDto> {
    await this.ensureConnected();
    return this.requireConnection().invoke<DisplayTokenResultDto>(
      'GetDisplayToken',
      roomCode,
      hostToken,
    );
  }

  async regenerateDisplayToken(
    roomCode: string,
    hostToken: string,
  ): Promise<DisplayTokenResultDto> {
    await this.ensureConnected();
    return this.requireConnection().invoke<DisplayTokenResultDto>(
      'RegenerateDisplayToken',
      roomCode,
      hostToken,
    );
  }

  async joinRoomAsDisplay(roomCode: string, displayToken: string): Promise<void> {
    await this.ensureConnected();
    await this.requireConnection().invoke('JoinRoomAsDisplay', roomCode, displayToken);
  }

  async getDisplayPlayersPage(
    roomCode: string,
    displayToken: string,
    page = 1,
    pageSize = 10,
  ): Promise<RoomPlayersPageDto> {
    await this.ensureConnected();
    return this.requireConnection().invoke<RoomPlayersPageDto>(
      'GetDisplayPlayersPage',
      roomCode,
      displayToken,
      page,
      pageSize,
    );
  }

  async getRoomPlayersPage(
    roomCode: string,
    page = 1,
    pageSize = 10,
  ): Promise<RoomPlayersPageDto> {
    await this.ensureConnected();
    return this.requireConnection().invoke<RoomPlayersPageDto>(
      'GetRoomPlayersPage',
      roomCode,
      page,
      pageSize,
    );
  }

  async joinRoomAsPlayer(
    roomCode: string,
    playerSessionId: string,
    displayName: string,
  ): Promise<void> {
    await this.ensureConnected();
    await this.requireConnection().invoke(
      'JoinRoomAsPlayer',
      roomCode,
      playerSessionId,
      displayName,
    );
  }

  async startNextRound(roomCode: string, hostToken: string): Promise<void> {
    await this.ensureConnected();
    await this.requireConnection().invoke('StartNextRound', roomCode, hostToken);
  }

  async startNextSong(roomCode: string, hostToken: string): Promise<void> {
    await this.ensureConnected();
    await this.requireConnection().invoke('StartNextSong', roomCode, hostToken);
  }

  async completeScoreboardReveal(roomCode: string, hostToken: string): Promise<void> {
    await this.ensureConnected();
    await this.requireConnection().invoke('CompleteScoreboardReveal', roomCode, hostToken);
  }

  async notifyStageRevealCompleted(roomCode: string, displayToken: string): Promise<void> {
    await this.ensureConnected();
    await this.requireConnection().invoke('NotifyStageRevealCompleted', roomCode, displayToken);
  }

  async getRoomScoreboards(roomCode: string): Promise<RoomScoreboardsDto> {
    await this.ensureConnected();
    return this.requireConnection().invoke<RoomScoreboardsDto>('GetRoomScoreboards', roomCode);
  }

  async confirmPlaybackStarted(
    roomCode: string,
    hostToken: string,
    roundId: string,
  ): Promise<void> {
    await this.ensureConnected();
    await this.requireConnection().invoke(
      'ConfirmPlaybackStarted',
      roomCode,
      hostToken,
      roundId,
    );
  }

  async pausePlayback(roomCode: string, hostToken: string, roundId: string): Promise<void> {
    await this.ensureConnected();
    await this.requireConnection().invoke('PausePlayback', roomCode, hostToken, roundId);
  }

  async skipCurrentSong(roomCode: string, hostToken: string, roundId: string): Promise<void> {
    await this.ensureConnected();
    await this.requireConnection().invoke('SkipCurrentSong', roomCode, hostToken, roundId);
  }

  async resumePlayback(
    roomCode: string,
    hostToken: string,
    roundId: string,
    audioCurrentTimeMs: number,
  ): Promise<void> {
    await this.ensureConnected();
    await this.requireConnection().invoke(
      'ResumePlayback',
      roomCode,
      hostToken,
      roundId,
      Math.max(0, Math.round(audioCurrentTimeMs)),
    );
  }

  async syncPlaybackTime(
    roomCode: string,
    hostToken: string,
    roundId: string,
    audioCurrentTimeMs: number,
  ): Promise<void> {
    await this.ensureConnected();
    await this.requireConnection().invoke(
      'SyncPlaybackTime',
      roomCode,
      hostToken,
      roundId,
      Math.max(0, Math.round(audioCurrentTimeMs)),
    );
  }

  async finishGame(roomCode: string, hostToken: string): Promise<void> {
    await this.ensureConnected();
    await this.requireConnection().invoke('FinishGame', roomCode, hostToken);
  }

  async getUpcomingQueue(roomCode: string, hostToken: string): Promise<RoomQueueDto> {
    await this.ensureConnected();
    return this.requireConnection().invoke<RoomQueueDto>('GetUpcomingQueue', roomCode, hostToken);
  }

  async searchRoundPlaylistTracks(
    roomCode: string,
    hostToken: string,
    gameRoundNumber: number,
    query: string | null = null,
    limit = 25,
  ): Promise<PlaylistTrackOptionDto[]> {
    await this.ensureConnected();
    return this.requireConnection().invoke<PlaylistTrackOptionDto[]>(
      'SearchRoundPlaylistTracks',
      roomCode,
      hostToken,
      gameRoundNumber,
      query,
      limit,
    );
  }

  async reorderRoundQueue(
    roomCode: string,
    hostToken: string,
    gameRoundNumber: number,
    orderedUpcomingTrackIds: string[],
  ): Promise<RoomQueueDto> {
    await this.ensureConnected();
    return this.requireConnection().invoke<RoomQueueDto>(
      'ReorderRoundQueue',
      roomCode,
      hostToken,
      gameRoundNumber,
      orderedUpcomingTrackIds,
    );
  }

  async replaceQueuedTrack(
    roomCode: string,
    hostToken: string,
    gameRoundNumber: number,
    songNumber: number,
    replacementTrackId: string,
  ): Promise<RoomQueueDto> {
    await this.ensureConnected();
    return this.requireConnection().invoke<RoomQueueDto>(
      'ReplaceQueuedTrack',
      roomCode,
      hostToken,
      gameRoundNumber,
      songNumber,
      replacementTrackId,
    );
  }

  async addTrackToRoundQueue(
    roomCode: string,
    hostToken: string,
    gameRoundNumber: number,
    trackId: string,
  ): Promise<RoomQueueDto> {
    await this.ensureConnected();
    return this.requireConnection().invoke<RoomQueueDto>(
      'AddTrackToRoundQueue',
      roomCode,
      hostToken,
      gameRoundNumber,
      trackId,
    );
  }

  async removeQueuedTrack(
    roomCode: string,
    hostToken: string,
    gameRoundNumber: number,
    songNumber: number,
  ): Promise<RoomQueueDto> {
    await this.ensureConnected();
    return this.requireConnection().invoke<RoomQueueDto>(
      'RemoveQueuedTrack',
      roomCode,
      hostToken,
      gameRoundNumber,
      songNumber,
    );
  }

  async setRoundSongCount(
    roomCode: string,
    hostToken: string,
    gameRoundNumber: number,
    targetSongCount: number,
  ): Promise<RoomQueueDto> {
    await this.ensureConnected();
    return this.requireConnection().invoke<RoomQueueDto>(
      'SetRoundSongCount',
      roomCode,
      hostToken,
      gameRoundNumber,
      Math.round(targetSongCount),
    );
  }

  async shuffleRoundQueue(
    roomCode: string,
    hostToken: string,
    gameRoundNumber: number,
  ): Promise<RoomQueueDto> {
    await this.ensureConnected();
    return this.requireConnection().invoke<RoomQueueDto>(
      'ShuffleRoundQueue',
      roomCode,
      hostToken,
      gameRoundNumber,
    );
  }

  async updateRoundPlaylist(
    roomCode: string,
    hostToken: string,
    gameRoundNumber: number,
    providerType: MusicProviderType,
    externalPlaylistId: string | null,
    playlistName: string | null,
  ): Promise<RoomQueueDto> {
    await this.ensureConnected();
    return this.requireConnection().invoke<RoomQueueDto>(
      'UpdateRoundPlaylist',
      roomCode,
      hostToken,
      gameRoundNumber,
      providerType,
      externalPlaylistId,
      playlistName,
    );
  }

  async getModerationRoster(
    roomCode: string,
    hostToken: string,
    search: string | null = null,
    page = 1,
    pageSize = 20,
  ): Promise<ModerationRosterPageDto> {
    await this.ensureConnected();
    return this.requireConnection().invoke<ModerationRosterPageDto>(
      'GetModerationRoster',
      roomCode,
      hostToken,
      search,
      page,
      pageSize,
    );
  }

  async adjustPlayerScore(
    roomCode: string,
    hostToken: string,
    playerId: string,
    gameRoundNumber: number,
    deltaPoints: number,
    reason: string | null = null,
  ): Promise<ModerationPlayerDto> {
    await this.ensureConnected();
    return this.requireConnection().invoke<ModerationPlayerDto>(
      'AdjustPlayerScore',
      roomCode,
      hostToken,
      playerId,
      gameRoundNumber,
      Math.round(deltaPoints),
      reason,
    );
  }

  async kickPlayer(
    roomCode: string,
    hostToken: string,
    playerId: string,
    reason: string | null = null,
  ): Promise<void> {
    await this.ensureConnected();
    await this.requireConnection().invoke('KickPlayer', roomCode, hostToken, playerId, reason);
  }

  async setAutoAdvance(
    roomCode: string,
    hostToken: string,
    enabled: boolean,
    summaryDurationMs = DEFAULT_SUMMARY_DURATION_MS,
  ): Promise<void> {
    await this.ensureConnected();
    await this.requireConnection().invoke(
      'SetAutoAdvance',
      roomCode,
      hostToken,
      enabled,
      Math.round(summaryDurationMs),
    );
  }

  async updateRoomOptions(
    roomCode: string,
    hostToken: string,
    options: UpdateRoomOptionsInputDto,
  ): Promise<RoomOptionsDto> {
    await this.ensureConnected();
    return this.requireConnection().invoke<RoomOptionsDto>(
      'UpdateRoomOptions',
      roomCode,
      hostToken,
      options,
    );
  }

  async submitGuess(
    roomCode: string,
    playerSessionId: string,
    roundId: string,
    guessText: string,
  ): Promise<void> {
    await this.ensureConnected();
    await this.requireConnection().invoke(
      'SubmitGuess',
      roomCode,
      playerSessionId,
      roundId,
      guessText,
    );
  }

  private getOrCreateConnection(): HubConnection {
    if (this.connection) {
      return this.connection;
    }

    const conn = this.connectionFactory();
    this.attachListeners(conn);
    this.connection = conn;
    return conn;
  }

  private requireConnection(): HubConnection {
    if (!this.connection) {
      throw new Error('SignalR connection is not initialized.');
    }

    return this.connection;
  }

  private attachListeners(conn: HubConnection): void {
    for (const eventName of SERVER_EVENT_NAMES) {
      conn.on(eventName, (...args: unknown[]) => {
        const listeners = this.eventListeners.get(eventName);
        if (!listeners) {
          return;
        }

        for (const listener of Array.from(listeners)) {
          listener(...args);
        }
      });
    }

    conn.onreconnected((connectionId) => {
      for (const callback of Array.from(this.reconnectedCallbacks)) {
        void Promise.resolve(callback(connectionId)).catch((err) => {
          console.error('SignalR onReconnected callback failed:', err);
        });
      }
    });

    conn.onreconnecting((error) => {
      for (const callback of Array.from(this.reconnectingCallbacks)) {
        callback(error);
      }
    });

    conn.onclose((error) => {
      for (const callback of Array.from(this.closedCallbacks)) {
        callback(error);
      }
    });
  }

  private detachListeners(conn: HubConnection): void {
    for (const eventName of SERVER_EVENT_NAMES) {
      conn.off(eventName);
    }
  }
}

export const gameHubClient = new GameHubClient();
