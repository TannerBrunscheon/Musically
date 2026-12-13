import { HubConnection, HubConnectionState } from '@microsoft/signalr';
import { createHostHubRpc } from '@/services/hub/hostHubRpc';
import {
  type ClosedCallback,
  createPinnedGameHubConnection,
  type GameClientEventName,
  type GameClientEvents,
  type HubInvokeFn,
  type ReconnectedCallback,
  type ReconnectingCallback,
  SERVER_EVENT_NAMES,
} from '@/services/hub/hubContracts';
import { createModerationHubRpc } from '@/services/hub/moderationHubRpc';
import { createOptionsHubRpc } from '@/services/hub/optionsHubRpc';
import { createPlayerAndStageHubRpc } from '@/services/hub/playerAndStageHubRpc';
import { createQueueHubRpc } from '@/services/hub/queueHubRpc';

export {
  GAME_HUB_RECONNECT_DELAYS_MS,
  GAME_HUB_URL,
  type ClosedCallback,
  type GameClientEventName,
  type GameClientEvents,
  type ReconnectedCallback,
  type ReconnectingCallback,
} from '@/services/hub/hubContracts';

/**
 * SignalR transport facade delegating feature RPCs to dedicated domain modules while
 * preserving a single pinned WebSocket connection and typed server-event registry.
 */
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

  private readonly hostRpc: ReturnType<typeof createHostHubRpc>;
  private readonly queueRpc: ReturnType<typeof createQueueHubRpc>;
  private readonly moderationRpc: ReturnType<typeof createModerationHubRpc>;
  private readonly optionsRpc: ReturnType<typeof createOptionsHubRpc>;
  private readonly playerAndStageRpc: ReturnType<typeof createPlayerAndStageHubRpc>;

  createRoom: ReturnType<typeof createHostHubRpc>['createRoom'];
  createGameRoom: ReturnType<typeof createHostHubRpc>['createGameRoom'];
  joinRoomAsHost: ReturnType<typeof createHostHubRpc>['joinRoomAsHost'];
  recoverHostToken: ReturnType<typeof createHostHubRpc>['recoverHostToken'];
  getDisplayToken: ReturnType<typeof createHostHubRpc>['getDisplayToken'];
  regenerateDisplayToken: ReturnType<typeof createHostHubRpc>['regenerateDisplayToken'];
  startNextRound: ReturnType<typeof createHostHubRpc>['startNextRound'];
  startNextSong: ReturnType<typeof createHostHubRpc>['startNextSong'];
  completeScoreboardReveal: ReturnType<typeof createHostHubRpc>['completeScoreboardReveal'];
  confirmPlaybackStarted: ReturnType<typeof createHostHubRpc>['confirmPlaybackStarted'];
  pausePlayback: ReturnType<typeof createHostHubRpc>['pausePlayback'];
  skipCurrentSong: ReturnType<typeof createHostHubRpc>['skipCurrentSong'];
  resumePlayback: ReturnType<typeof createHostHubRpc>['resumePlayback'];
  syncPlaybackTime: ReturnType<typeof createHostHubRpc>['syncPlaybackTime'];
  finishGame: ReturnType<typeof createHostHubRpc>['finishGame'];

  getUpcomingQueue: ReturnType<typeof createQueueHubRpc>['getUpcomingQueue'];
  searchRoundPlaylistTracks: ReturnType<typeof createQueueHubRpc>['searchRoundPlaylistTracks'];
  reorderRoundQueue: ReturnType<typeof createQueueHubRpc>['reorderRoundQueue'];
  replaceQueuedTrack: ReturnType<typeof createQueueHubRpc>['replaceQueuedTrack'];
  addTrackToRoundQueue: ReturnType<typeof createQueueHubRpc>['addTrackToRoundQueue'];
  removeQueuedTrack: ReturnType<typeof createQueueHubRpc>['removeQueuedTrack'];
  setRoundSongCount: ReturnType<typeof createQueueHubRpc>['setRoundSongCount'];
  shuffleRoundQueue: ReturnType<typeof createQueueHubRpc>['shuffleRoundQueue'];
  updateRoundPlaylist: ReturnType<typeof createQueueHubRpc>['updateRoundPlaylist'];

  getRoomPlayersPage: ReturnType<typeof createModerationHubRpc>['getRoomPlayersPage'];
  getModerationRoster: ReturnType<typeof createModerationHubRpc>['getModerationRoster'];
  adjustPlayerScore: ReturnType<typeof createModerationHubRpc>['adjustPlayerScore'];
  kickPlayer: ReturnType<typeof createModerationHubRpc>['kickPlayer'];

  setAutoAdvance: ReturnType<typeof createOptionsHubRpc>['setAutoAdvance'];
  updateRoomOptions: ReturnType<typeof createOptionsHubRpc>['updateRoomOptions'];

  joinRoomAsDisplay: ReturnType<typeof createPlayerAndStageHubRpc>['joinRoomAsDisplay'];
  getDisplayPlayersPage: ReturnType<typeof createPlayerAndStageHubRpc>['getDisplayPlayersPage'];
  joinRoomAsPlayer: ReturnType<typeof createPlayerAndStageHubRpc>['joinRoomAsPlayer'];
  notifyStageRevealCompleted: ReturnType<
    typeof createPlayerAndStageHubRpc
  >['notifyStageRevealCompleted'];
  getRoomScoreboards: ReturnType<typeof createPlayerAndStageHubRpc>['getRoomScoreboards'];
  submitGuess: ReturnType<typeof createPlayerAndStageHubRpc>['submitGuess'];

  constructor(connectionFactory: () => HubConnection = createPinnedGameHubConnection) {
    this.connectionFactory = connectionFactory;
    const invoke: HubInvokeFn = (methodName, ...args) => this.invokeHub(methodName, ...args);

    this.hostRpc = createHostHubRpc(invoke);
    this.queueRpc = createQueueHubRpc(invoke);
    this.moderationRpc = createModerationHubRpc(invoke);
    this.optionsRpc = createOptionsHubRpc(invoke);
    this.playerAndStageRpc = createPlayerAndStageHubRpc(invoke);

    this.createRoom = this.hostRpc.createRoom;
    this.createGameRoom = this.hostRpc.createGameRoom;
    this.joinRoomAsHost = this.hostRpc.joinRoomAsHost;
    this.recoverHostToken = this.hostRpc.recoverHostToken;
    this.getDisplayToken = this.hostRpc.getDisplayToken;
    this.regenerateDisplayToken = this.hostRpc.regenerateDisplayToken;
    this.startNextRound = this.hostRpc.startNextRound;
    this.startNextSong = this.hostRpc.startNextSong;
    this.completeScoreboardReveal = this.hostRpc.completeScoreboardReveal;
    this.confirmPlaybackStarted = this.hostRpc.confirmPlaybackStarted;
    this.pausePlayback = this.hostRpc.pausePlayback;
    this.skipCurrentSong = this.hostRpc.skipCurrentSong;
    this.resumePlayback = this.hostRpc.resumePlayback;
    this.syncPlaybackTime = this.hostRpc.syncPlaybackTime;
    this.finishGame = this.hostRpc.finishGame;

    this.getUpcomingQueue = this.queueRpc.getUpcomingQueue;
    this.searchRoundPlaylistTracks = this.queueRpc.searchRoundPlaylistTracks;
    this.reorderRoundQueue = this.queueRpc.reorderRoundQueue;
    this.replaceQueuedTrack = this.queueRpc.replaceQueuedTrack;
    this.addTrackToRoundQueue = this.queueRpc.addTrackToRoundQueue;
    this.removeQueuedTrack = this.queueRpc.removeQueuedTrack;
    this.setRoundSongCount = this.queueRpc.setRoundSongCount;
    this.shuffleRoundQueue = this.queueRpc.shuffleRoundQueue;
    this.updateRoundPlaylist = this.queueRpc.updateRoundPlaylist;

    this.getRoomPlayersPage = this.moderationRpc.getRoomPlayersPage;
    this.getModerationRoster = this.moderationRpc.getModerationRoster;
    this.adjustPlayerScore = this.moderationRpc.adjustPlayerScore;
    this.kickPlayer = this.moderationRpc.kickPlayer;

    this.setAutoAdvance = this.optionsRpc.setAutoAdvance;
    this.updateRoomOptions = this.optionsRpc.updateRoomOptions;

    this.joinRoomAsDisplay = this.playerAndStageRpc.joinRoomAsDisplay;
    this.getDisplayPlayersPage = this.playerAndStageRpc.getDisplayPlayersPage;
    this.joinRoomAsPlayer = this.playerAndStageRpc.joinRoomAsPlayer;
    this.notifyStageRevealCompleted = this.playerAndStageRpc.notifyStageRevealCompleted;
    this.getRoomScoreboards = this.playerAndStageRpc.getRoomScoreboards;
    this.submitGuess = this.playerAndStageRpc.submitGuess;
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

  private async invokeHub<T = void>(methodName: string, ...args: unknown[]): Promise<T> {
    await this.ensureConnected();
    return this.requireConnection().invoke<T>(methodName, ...args);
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
