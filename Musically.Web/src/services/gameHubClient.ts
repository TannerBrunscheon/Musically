import { HubConnection, HubConnectionState } from '@microsoft/signalr';
import { createChatHubRpc } from '@/services/hub/chatHubRpc';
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

  readonly host: ReturnType<typeof createHostHubRpc>;
  readonly chat: ReturnType<typeof createChatHubRpc>;
  readonly queue: ReturnType<typeof createQueueHubRpc>;
  readonly moderation: ReturnType<typeof createModerationHubRpc>;
  readonly options: ReturnType<typeof createOptionsHubRpc>;
  readonly player: ReturnType<typeof createPlayerAndStageHubRpc>;

  constructor(connectionFactory: () => HubConnection = createPinnedGameHubConnection) {
    this.connectionFactory = connectionFactory;
    const invoke: HubInvokeFn = (methodName, ...args) => this.invokeHub(methodName, ...args);

    this.host = createHostHubRpc(invoke);
    this.chat = createChatHubRpc(invoke);
    this.queue = createQueueHubRpc(invoke);
    this.moderation = createModerationHubRpc(invoke);
    this.options = createOptionsHubRpc(invoke);
    this.player = createPlayerAndStageHubRpc(invoke);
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
