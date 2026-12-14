export interface SpotifyTokenResponse {
  accessToken: string;
  expiresAtUtc?: string;
}

export interface SpotifyPlaybackState {
  paused: boolean;
  position: number;
  duration?: number;
  track_window?: {
    current_track?: {
      uri?: string;
    };
  };
}

export interface SpotifySdkPlayer {
  connect(): Promise<boolean>;
  disconnect(): void;
  activateElement?(): Promise<void>;
  pause(): Promise<void>;
  resume(): Promise<void>;
  seek(positionMs: number): Promise<void>;
  setVolume(volume: number): Promise<void>;
  addListener(event: 'ready', cb: (payload: { device_id: string }) => void): void;
  addListener(event: 'not_ready', cb: (payload: { device_id: string }) => void): void;
  addListener(
    event: 'player_state_changed',
    cb: (state: SpotifyPlaybackState | null) => void,
  ): void;
  addListener(
    event: 'initialization_error' | 'authentication_error' | 'account_error' | 'playback_error',
    cb: (payload: { message: string }) => void,
  ): void;
}

export interface SpotifySdkConstructor {
  new (options: {
    name: string;
    getOAuthToken: (cb: (token: string) => void) => void;
    volume?: number;
  }): SpotifySdkPlayer;
}

export interface SpotifyPlayerOptions {
  fetchToken?: () => Promise<string>;
  getSdkConstructor?: () => Promise<SpotifySdkConstructor>;
  startRemotePlayback?: (
    deviceId: string,
    accessToken: string,
    playbackUri: string,
    positionMs: number,
  ) => Promise<void>;
  delay?: (ms: number) => Promise<void>;
  retryDelaysMs?: number[];
}

export class SpotifyPlaybackApiError extends Error {
  readonly status: number;

  constructor(status: number, message: string) {
    super(message);
    this.name = 'SpotifyPlaybackApiError';
    this.status = status;
  }
}
