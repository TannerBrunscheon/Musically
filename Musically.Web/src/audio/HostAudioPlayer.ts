import type { AudioOutputDeviceOption, MusicProviderType } from '@/types/game';
import { fetchJson } from '@/utils/sessionStorage';

type SinkSelectableAudioElement = {
  setSinkId?: (sinkId: string) => Promise<void>;
};

/**
 * Returns true when the current browser supports `HTMLMediaElement.setSinkId` hardware speaker routing.
 */
export function supportsHtml5AudioOutputSelection(): boolean {
  if (typeof HTMLMediaElement === 'undefined') {
    return false;
  }
  return typeof (HTMLMediaElement.prototype as unknown as SinkSelectableAudioElement).setSinkId === 'function';
}

/**
 * Enumerates available audio output devices on supported browsers, returning an empty list when unavailable.
 */
export async function enumerateAudioOutputDevices(): Promise<AudioOutputDeviceOption[]> {
  if (
    !supportsHtml5AudioOutputSelection() ||
    typeof navigator === 'undefined' ||
    typeof navigator.mediaDevices?.enumerateDevices !== 'function'
  ) {
    return [];
  }

  try {
    const devices = await navigator.mediaDevices.enumerateDevices();
    const outputs = devices.filter((device) => device.kind === 'audiooutput');
    return outputs.map((device, index) => ({
      deviceId: device.deviceId || 'default',
      label:
        device.label?.trim() ||
        (device.deviceId === 'default' || index === 0 ? 'System Default Speaker' : `Speaker ${index + 1}`),
    }));
  } catch {
    return [];
  }
}

export interface HostAudioCallbacks {
  onPlaying: () => void;
  onError?: (error: Error) => void;
  onEnded?: () => void;
}

export interface IHostAudioPlayer {
  unlockFromGesture(): Promise<void>;
  loadAndPlay(
    playbackUri: string,
    startOffsetMs: number,
    callbacks: HostAudioCallbacks,
  ): Promise<void>;
  seekAndResume(
    playbackUri: string,
    offsetMs: number,
    callbacks: HostAudioCallbacks,
    startOffsetMs?: number,
  ): Promise<void>;
  fadeOutToStop(durationMs?: number): Promise<void>;
  setSinkId?(sinkId: string): Promise<void>;
  getCurrentElapsedMs(): number;
  dispose(): void;
}

export const DEFAULT_FADE_OUT_MS = 800;

// Valid 10 ms (441 samples @ 44.1 kHz 16-bit mono) silent PCM WAV used solely to bless
// an HTMLAudioElement during a user gesture (Firefox rejects 0-sample WAV data chunks).
export const SILENT_WAV_DATA_URI =
  'data:audio/wav;base64,UklGRpYDAABXQVZFZm10IBAAAAABAAEARKwAAIhYAQACABAAZGF0YXIDAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=';

const FADE_TICK_MS = 16;

function defaultCreateAudioElement(): HTMLAudioElement {
  const audio = new Audio();
  audio.preload = 'auto';
  return audio;
}

/**
 * HTML5 `<audio>` host playback implementation for `/media/{trackId}` and direct CDN URLs.
 */
export class Html5AudioPlayer implements IHostAudioPlayer {
  private readonly createAudioElement: () => HTMLAudioElement;
  private audio: HTMLAudioElement | null = null;
  private preferredSinkId: string | null = null;
  private startOffsetMs = 0;
  private activePlaybackToken = 0;
  private cleanupListeners: (() => void) | null = null;
  private fadeTimerId: ReturnType<typeof setInterval> | null = null;
  private resolvePendingFade: (() => void) | null = null;

  constructor(createAudioElement: () => HTMLAudioElement = defaultCreateAudioElement) {
    this.createAudioElement = createAudioElement;
  }

  async unlockFromGesture(): Promise<void> {
    const audio = this.ensureAudioElement();
    const hadSource = Boolean(audio.getAttribute('src') || audio.src);
    if (!hadSource) {
      audio.src = SILENT_WAV_DATA_URI;
    }

    const previousMuted = audio.muted;
    audio.muted = true;
    try {
      await audio.play();
      audio.pause();
      audio.currentTime = 0;
    } catch (err) {
      // Ignore silent-WAV codec quirks when the caller wasn't denied autoplay permission;
      // actual track playback immediately assigns the real /media/{trackId} MP3 URI.
      const isPermissionDenied = err instanceof Error && err.name === 'NotAllowedError';
      if (hadSource || isPermissionDenied) {
        throw err;
      }
    } finally {
      audio.muted = previousMuted;
      if (!hadSource) {
        audio.removeAttribute('src');
        audio.load();
      }
    }
  }

  async loadAndPlay(
    playbackUri: string,
    startOffsetMs: number,
    callbacks: HostAudioCallbacks,
  ): Promise<void> {
    this.startOffsetMs = Math.max(0, startOffsetMs);
    await this.startPlayback(playbackUri, this.startOffsetMs, callbacks);
  }

  async seekAndResume(
    playbackUri: string,
    offsetMs: number,
    callbacks: HostAudioCallbacks,
    startOffsetMs = 0,
  ): Promise<void> {
    this.startOffsetMs = Math.max(0, startOffsetMs);
    const targetPositionMs = this.startOffsetMs + Math.max(0, offsetMs);
    await this.startPlayback(playbackUri, targetPositionMs, callbacks);
  }

  fadeOutToStop(durationMs = DEFAULT_FADE_OUT_MS): Promise<void> {
    this.cancelFade();
    const audio = this.audio;
    if (!audio || audio.paused || durationMs <= 0) {
      if (audio) {
        audio.pause();
        audio.currentTime = 0;
        audio.volume = 1;
      }
      return Promise.resolve();
    }

    const initialVolume = Number.isFinite(audio.volume) ? Math.min(1, Math.max(0, audio.volume)) : 1;
    if (initialVolume <= 0) {
      audio.pause();
      audio.currentTime = 0;
      audio.volume = 1;
      return Promise.resolve();
    }

    const startedAt = Date.now();
    return new Promise<void>((resolve) => {
      this.resolvePendingFade = resolve;
      this.fadeTimerId = setInterval(() => {
        const elapsed = Date.now() - startedAt;
        const progress = Math.min(1, elapsed / durationMs);
        const nextVolume = Math.max(0, initialVolume * (1 - progress));
        audio.volume = nextVolume;

        if (progress >= 1) {
          this.cancelFade(false);
          audio.pause();
          audio.currentTime = 0;
          audio.volume = 1;
          resolve();
        }
      }, FADE_TICK_MS);
    });
  }

  async setSinkId(sinkId: string): Promise<void> {
    this.preferredSinkId = sinkId;
    if (!this.audio) {
      return;
    }

    const selectable = this.audio as unknown as SinkSelectableAudioElement;
    if (typeof selectable.setSinkId === 'function') {
      await selectable.setSinkId(sinkId);
    }
  }

  getCurrentElapsedMs(): number {
    if (!this.audio) {
      return 0;
    }

    const currentMs = (this.audio.currentTime || 0) * 1000;
    return Math.max(0, Math.round(currentMs - this.startOffsetMs));
  }

  dispose(): void {
    this.activePlaybackToken += 1;
    this.cancelFade();
    this.clearEventListeners();

    if (this.audio) {
      this.audio.pause();
      this.audio.removeAttribute('src');
      this.audio.load();
      this.audio = null;
    }
    this.startOffsetMs = 0;
  }

  private ensureAudioElement(): HTMLAudioElement {
    if (!this.audio) {
      this.audio = this.createAudioElement();
      if (this.preferredSinkId) {
        const selectable = this.audio as unknown as SinkSelectableAudioElement;
        if (typeof selectable.setSinkId === 'function') {
          void selectable.setSinkId(this.preferredSinkId).catch(() => {
            // Ignore sink reassignment errors for disconnected devices; browser falls back to OS default.
          });
        }
      }
    }
    return this.audio;
  }

  private async startPlayback(
    playbackUri: string,
    targetPositionMs: number,
    callbacks: HostAudioCallbacks,
  ): Promise<void> {
    this.cancelFade();
    this.clearEventListeners();

    const token = ++this.activePlaybackToken;
    const audio = this.ensureAudioElement();
    audio.volume = 1;
    audio.muted = false;

    let playingNotified = false;
    const targetSeconds = Math.max(0, targetPositionMs / 1000);

    const applyInitialSeek = () => {
      if (token !== this.activePlaybackToken) {
        return;
      }

      if (targetSeconds > 0) {
        audio.currentTime = targetSeconds;
      } else {
        audio.currentTime = 0;
      }
    };

    const handleLoadedMetadata = () => {
      applyInitialSeek();
    };

    const handlePlaying = () => {
      if (token !== this.activePlaybackToken || playingNotified) {
        return;
      }
      playingNotified = true;
      callbacks.onPlaying();
    };

    const handleEnded = () => {
      if (token !== this.activePlaybackToken) {
        return;
      }
      callbacks.onEnded?.();
    };

    const handleError = () => {
      if (token !== this.activePlaybackToken) {
        return;
      }
      const mediaMessage = audio.error?.message || 'HTML5 audio playback failed.';
      callbacks.onError?.(new Error(mediaMessage));
    };

    audio.addEventListener('loadedmetadata', handleLoadedMetadata);
    audio.addEventListener('playing', handlePlaying);
    audio.addEventListener('ended', handleEnded);
    audio.addEventListener('error', handleError);

    this.cleanupListeners = () => {
      audio.removeEventListener('loadedmetadata', handleLoadedMetadata);
      audio.removeEventListener('playing', handlePlaying);
      audio.removeEventListener('ended', handleEnded);
      audio.removeEventListener('error', handleError);
    };

    audio.src = playbackUri;
    audio.load();
    if (audio.readyState >= 1) {
      applyInitialSeek();
    }

    try {
      await audio.play();
    } catch (err) {
      if (token === this.activePlaybackToken) {
        const error = err instanceof Error ? err : new Error('Audio playback failed.');
        callbacks.onError?.(error);
      }
      throw err;
    }
  }

  private clearEventListeners(): void {
    this.cleanupListeners?.();
    this.cleanupListeners = null;
  }

  private cancelFade(resolveEarly = true): void {
    if (this.fadeTimerId !== null) {
      clearInterval(this.fadeTimerId);
      this.fadeTimerId = null;
    }

    if (resolveEarly && this.resolvePendingFade) {
      const resolve = this.resolvePendingFade;
      this.resolvePendingFade = null;
      resolve();
    } else {
      this.resolvePendingFade = null;
    }
  }
}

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

const SPOTIFY_SDK_SCRIPT_URL = 'https://sdk.scdn.co/spotify-player.js';

interface SpotifyWindow extends Window {
  Spotify?: {
    Player?: SpotifySdkConstructor;
  };
  onSpotifyWebPlaybackSDKReady?: () => void;
}

/**
 * Checks whether the current browser supports Widevine EME/DRM required by the Spotify Web Playback SDK.
 */
export async function isSpotifyDrmSupported(): Promise<boolean> {
  if (typeof navigator === 'undefined' || typeof navigator.requestMediaKeySystemAccess !== 'function') {
    return false;
  }

  try {
    await navigator.requestMediaKeySystemAccess('com.widevine.alpha', [
      {
        initDataTypes: ['cenc'],
        audioCapabilities: [
          {
            contentType: 'audio/mp4; codecs="mp4a.40.2"',
          },
        ],
      },
    ]);
    return true;
  } catch {
    return false;
  }
}

export async function fetchSpotifyAccessToken(): Promise<string> {
  const response = await fetchJson<SpotifyTokenResponse>('/api/music/spotify/token');
  if (!response?.accessToken) {
    throw new Error('Spotify access token response was empty.');
  }
  return response.accessToken;
}

async function defaultGetSpotifySdkConstructor(): Promise<SpotifySdkConstructor> {
  const win = window as SpotifyWindow;
  if (win.Spotify?.Player) {
    return win.Spotify.Player;
  }

  return new Promise<SpotifySdkConstructor>((resolve, reject) => {
    const existingScript = document.querySelector<HTMLScriptElement>(
      `script[src="${SPOTIFY_SDK_SCRIPT_URL}"]`,
    );

    const prevCallback = win.onSpotifyWebPlaybackSDKReady;
    win.onSpotifyWebPlaybackSDKReady = () => {
      prevCallback?.();
      if (win.Spotify?.Player) {
        resolve(win.Spotify.Player);
      } else {
        reject(new Error('Spotify Web Playback SDK loaded without Spotify.Player.'));
      }
    };

    if (!existingScript) {
      const script = document.createElement('script');
      script.src = SPOTIFY_SDK_SCRIPT_URL;
      script.async = true;
      script.onerror = () => reject(new Error('Failed to load Spotify Web Playback SDK script.'));
      document.head.appendChild(script);
    }
  });
}

const DEFAULT_SPOTIFY_RETRY_DELAYS_MS = [250, 500, 1000];

function waitMs(ms: number): Promise<void> {
  return new Promise((resolve) => setTimeout(resolve, ms));
}

function isDeviceNotFoundError(err: unknown): boolean {
  if (err instanceof SpotifyPlaybackApiError) {
    return err.status === 404;
  }
  return err instanceof Error && /\b404\b|device not found/i.test(err.message);
}

async function readSpotifyErrorMessage(response: Response): Promise<string | null> {
  try {
    const body = (await response.json()) as { error?: { message?: string } };
    const message = body?.error?.message?.trim();
    return message ? message : null;
  } catch {
    return null;
  }
}

async function transferSpotifyPlaybackDevice(deviceId: string, accessToken: string): Promise<void> {
  try {
    await fetch('https://api.spotify.com/v1/me/player', {
      method: 'PUT',
      headers: {
        Authorization: `Bearer ${accessToken}`,
        'Content-Type': 'application/json',
      },
      body: JSON.stringify({
        device_ids: [deviceId],
        play: false,
      }),
    });
  } catch {
    // Ignore transient transfer failures; the subsequent /play attempt determines outcome.
  }
}

async function sendSpotifyPlayRequest(
  deviceId: string,
  accessToken: string,
  playbackUri: string,
  positionMs: number,
): Promise<Response> {
  return fetch(
    `https://api.spotify.com/v1/me/player/play?device_id=${encodeURIComponent(deviceId)}`,
    {
      method: 'PUT',
      headers: {
        Authorization: `Bearer ${accessToken}`,
        'Content-Type': 'application/json',
      },
      body: JSON.stringify({
        uris: [playbackUri],
        position_ms: Math.max(0, Math.round(positionMs)),
      }),
    },
  );
}

export async function defaultStartSpotifyPlayback(
  deviceId: string,
  accessToken: string,
  playbackUri: string,
  positionMs: number,
  delay: (ms: number) => Promise<void> = waitMs,
  retryDelaysMs: readonly number[] = DEFAULT_SPOTIFY_RETRY_DELAYS_MS,
): Promise<void> {
  let response = await sendSpotifyPlayRequest(deviceId, accessToken, playbackUri, positionMs);
  if (response.ok) {
    return;
  }

  // Newly ready Spotify Web Playback SDK devices can return 404 briefly before Spotify Connect
  // finishes device registration or until playback is explicitly transferred to the device.
  if (response.status === 404) {
    for (const delayMs of retryDelaysMs) {
      await transferSpotifyPlaybackDevice(deviceId, accessToken);
      if (delayMs > 0) {
        await delay(delayMs);
      }
      response = await sendSpotifyPlayRequest(deviceId, accessToken, playbackUri, positionMs);
      if (response.ok) {
        return;
      }
      if (response.status !== 404) {
        break;
      }
    }
  }

  const detail = await readSpotifyErrorMessage(response);
  throw new SpotifyPlaybackApiError(
    response.status,
    detail
      ? `Spotify playback transfer failed with status ${response.status}: ${detail}`
      : `Spotify playback transfer failed with status ${response.status}.`,
  );
}

/**
 * Spotify Web Playback SDK implementation (Card 005 seam).
 * Normalizes playback position relative to `startOffsetMs` and waits for
 * active non-paused `player_state_changed` advancement before confirming playback start.
 */
export class SpotifyWebPlaybackPlayer implements IHostAudioPlayer {
  private readonly fetchToken: () => Promise<string>;
  private readonly getSdkConstructor: () => Promise<SpotifySdkConstructor>;
  private readonly startRemotePlayback: (
    deviceId: string,
    accessToken: string,
    playbackUri: string,
    positionMs: number,
  ) => Promise<void>;

  private player: SpotifySdkPlayer | null = null;
  private deviceId: string | null = null;
  private deviceNeedsReconnect = false;
  private connectingPromise: Promise<string> | null = null;
  private connectionGeneration = 0;
  private startOffsetMs = 0;
  private resumeTargetMs = 0;
  private isResumePlayback = false;
  private expectedTrackUri: string | null = null;
  private activeCallbacks: HostAudioCallbacks | null = null;
  private playingNotified = false;
  private lastKnownPositionMs = 0;
  private lastStateUpdatedAtMs = 0;
  private isPaused = true;
  private fadeTimerId: ReturnType<typeof setInterval> | null = null;
  private resolvePendingFade: (() => void) | null = null;

  constructor(options: SpotifyPlayerOptions = {}) {
    const delay = options.delay ?? waitMs;
    const retryDelaysMs = options.retryDelaysMs ?? DEFAULT_SPOTIFY_RETRY_DELAYS_MS;
    this.fetchToken = options.fetchToken ?? fetchSpotifyAccessToken;
    this.getSdkConstructor = options.getSdkConstructor ?? defaultGetSpotifySdkConstructor;
    this.startRemotePlayback =
      options.startRemotePlayback ??
      ((deviceId, accessToken, playbackUri, positionMs) =>
        defaultStartSpotifyPlayback(deviceId, accessToken, playbackUri, positionMs, delay, retryDelaysMs));
  }

  async unlockFromGesture(): Promise<void> {
    const drmSupported = await isSpotifyDrmSupported();
    if (!drmSupported) {
      throw new Error(
        'Spotify Web Playback requires a desktop browser with Widevine DRM (EME) support.',
      );
    }

    if (this.deviceNeedsReconnect) {
      await this.reconnectPlayer();
    } else {
      await this.ensureConnectedPlayer();
    }
    await this.activatePlayerElement();
  }

  async loadAndPlay(
    playbackUri: string,
    startOffsetMs: number,
    callbacks: HostAudioCallbacks,
  ): Promise<void> {
    this.startOffsetMs = Math.max(0, startOffsetMs);
    this.resumeTargetMs = this.startOffsetMs;
    this.isResumePlayback = false;
    await this.beginSpotifyTrack(playbackUri, this.startOffsetMs, callbacks);
  }

  async seekAndResume(
    playbackUri: string,
    offsetMs: number,
    callbacks: HostAudioCallbacks,
    startOffsetMs = 0,
  ): Promise<void> {
    this.startOffsetMs = Math.max(0, startOffsetMs);
    const targetMs = this.startOffsetMs + Math.max(0, offsetMs);
    this.resumeTargetMs = targetMs;
    this.isResumePlayback = true;
    await this.beginSpotifyTrack(playbackUri, targetMs, callbacks);
  }

  fadeOutToStop(durationMs = DEFAULT_FADE_OUT_MS): Promise<void> {
    this.cancelFade();
    const player = this.player;
    if (!player || this.isPaused || durationMs <= 0) {
      this.isPaused = true;
      void player?.pause();
      void player?.setVolume(1);
      return Promise.resolve();
    }

    const startedAt = Date.now();
    return new Promise<void>((resolve) => {
      this.resolvePendingFade = resolve;
      this.fadeTimerId = setInterval(() => {
        const elapsed = Date.now() - startedAt;
        const progress = Math.min(1, elapsed / durationMs);
        void player.setVolume(Math.max(0, 1 - progress));

        if (progress >= 1) {
          this.cancelFade(false);
          this.isPaused = true;
          void player.pause().finally(() => {
            void player.setVolume(1);
            resolve();
          });
        }
      }, FADE_TICK_MS);
    });
  }

  getCurrentElapsedMs(): number {
    if (this.lastStateUpdatedAtMs === 0) {
      return 0;
    }

    const driftDelta = this.isPaused ? 0 : Math.max(0, Date.now() - this.lastStateUpdatedAtMs);
    const absolutePositionMs = this.lastKnownPositionMs + driftDelta;
    return Math.max(0, Math.round(absolutePositionMs - this.startOffsetMs));
  }

  dispose(): void {
    this.cancelFade();
    this.connectionGeneration++;
    this.connectingPromise = null;
    this.activeCallbacks = null;
    this.expectedTrackUri = null;
    this.deviceId = null;
    this.deviceNeedsReconnect = false;
    this.lastKnownPositionMs = 0;
    this.lastStateUpdatedAtMs = 0;
    this.isPaused = true;
    this.player?.disconnect();
    this.player = null;
  }

  /**
   * Processes a Spotify `player_state_changed` event; exposed as a method for deterministic testing.
   */
  handlePlayerStateChanged(state: SpotifyPlaybackState | null): void {
    if (!state) {
      return;
    }

    const activeUri = state.track_window?.current_track?.uri;
    if (this.expectedTrackUri && activeUri && activeUri !== this.expectedTrackUri) {
      return;
    }

    const wasPlaying = !this.isPaused;
    this.isPaused = state.paused;
    this.lastKnownPositionMs = Math.max(0, state.position);
    this.lastStateUpdatedAtMs = Date.now();

    const hasAdvanced = this.isResumePlayback
      ? state.position >= this.resumeTargetMs && state.position > this.startOffsetMs
      : state.position > this.startOffsetMs;

    if (!state.paused && !this.playingNotified && hasAdvanced) {
      this.playingNotified = true;
      this.activeCallbacks?.onPlaying();
    } else if (wasPlaying && state.paused && state.position === 0 && state.duration && state.duration > 0) {
      this.activeCallbacks?.onEnded?.();
    }
  }

  private async beginSpotifyTrack(
    playbackUri: string,
    targetPositionMs: number,
    callbacks: HostAudioCallbacks,
  ): Promise<void> {
    this.cancelFade();
    this.expectedTrackUri = playbackUri;
    this.activeCallbacks = callbacks;
    this.playingNotified = false;
    this.lastKnownPositionMs = targetPositionMs;
    this.lastStateUpdatedAtMs = Date.now();
    this.isPaused = true;

    let deviceId = this.deviceNeedsReconnect
      ? await this.reconnectPlayer()
      : await this.ensureConnectedPlayer();
    let token = await this.fetchToken();

    await this.player?.setVolume(1);

    try {
      await this.startRemotePlayback(deviceId, token, playbackUri, targetPositionMs);
      this.deviceNeedsReconnect = false;
    } catch (err) {
      if (!isDeviceNotFoundError(err)) {
        throw err;
      }

      // If Spotify Connect still reports 404 after transfer/retry, tear down and mint a fresh SDK device once.
      this.deviceNeedsReconnect = true;
      deviceId = await this.reconnectPlayer();
      await this.activatePlayerElement();
      token = await this.fetchToken();
      await this.player?.setVolume(1);
      try {
        await this.startRemotePlayback(deviceId, token, playbackUri, targetPositionMs);
        this.deviceNeedsReconnect = false;
      } catch (retryErr) {
        if (isDeviceNotFoundError(retryErr)) {
          this.deviceNeedsReconnect = true;
        }
        throw retryErr;
      }
    }
  }

  private async activatePlayerElement(): Promise<void> {
    try {
      await this.player?.activateElement?.();
    } catch {
      // Ignore if current browser/SDK version does not expose activateElement.
    }
  }

  private async reconnectPlayer(): Promise<string> {
    this.connectionGeneration++;
    this.deviceNeedsReconnect = false;
    this.deviceId = null;
    this.connectingPromise = null;
    const oldPlayer = this.player;
    this.player = null;
    oldPlayer?.disconnect();
    return this.ensureConnectedPlayer();
  }

  private async ensureConnectedPlayer(): Promise<string> {
    if (this.player && this.deviceId && !this.deviceNeedsReconnect) {
      return this.deviceId;
    }

    if (this.connectingPromise) {
      return this.connectingPromise;
    }

    if (this.player) {
      const stalePlayer = this.player;
      this.player = null;
      this.deviceId = null;
      stalePlayer.disconnect();
    }

    const generation = ++this.connectionGeneration;
    const connectPromise = (async () => {
      const SdkPlayer = await this.getSdkConstructor();
      if (generation !== this.connectionGeneration) {
        throw new Error('Spotify player connection was superseded.');
      }

      const player = new SdkPlayer({
        name: 'Musically Host Player',
        getOAuthToken: (cb) => {
          void this.fetchToken()
            .then((token) => cb(token))
            .catch((err) => {
              const error = err instanceof Error ? err : new Error('Failed to fetch Spotify token.');
              this.activeCallbacks?.onError?.(error);
            });
        },
        volume: 1,
      });

      const readyDeviceId = await new Promise<string>((resolve, reject) => {
        let settled = false;
        player.addListener('ready', ({ device_id }) => {
          if (generation !== this.connectionGeneration) {
            player.disconnect();
            if (!settled) {
              settled = true;
              reject(new Error('Spotify player connection was superseded.'));
            }
            return;
          }
          this.deviceId = device_id;
          this.deviceNeedsReconnect = false;
          if (!settled) {
            settled = true;
            resolve(device_id);
          }
        });
        player.addListener('not_ready', () => {
          if (generation !== this.connectionGeneration) {
            return;
          }
          this.deviceId = null;
          this.deviceNeedsReconnect = true;
        });
        player.addListener('player_state_changed', (state) => {
          if (generation !== this.connectionGeneration) {
            return;
          }
          this.handlePlayerStateChanged(state);
        });
        for (const errorEvent of [
          'initialization_error',
          'authentication_error',
          'account_error',
          'playback_error',
        ] as const) {
          player.addListener(errorEvent, ({ message }) => {
            if (generation !== this.connectionGeneration) {
              return;
            }
            if (errorEvent !== 'playback_error') {
              this.deviceId = null;
              this.deviceNeedsReconnect = true;
            }
            const error = new Error(message);
            this.activeCallbacks?.onError?.(error);
            if (!settled) {
              settled = true;
              reject(error);
            }
          });
        }

        void player.connect().then(
          (connected) => {
            if (!connected && !settled) {
              settled = true;
              player.disconnect();
              reject(new Error('Failed to connect Spotify Web Playback SDK player.'));
            }
          },
          (err) => {
            if (!settled) {
              settled = true;
              player.disconnect();
              reject(err instanceof Error ? err : new Error('Failed to connect Spotify Web Playback SDK player.'));
            }
          },
        );
      });

      if (generation !== this.connectionGeneration) {
        player.disconnect();
        throw new Error('Spotify player connection was superseded.');
      }

      this.player = player;
      return readyDeviceId;
    })().finally(() => {
      if (this.connectingPromise === connectPromise) {
        this.connectingPromise = null;
      }
    });

    this.connectingPromise = connectPromise;
    return connectPromise;
  }

  private cancelFade(resolveEarly = true): void {
    if (this.fadeTimerId !== null) {
      clearInterval(this.fadeTimerId);
      this.fadeTimerId = null;
    }

    if (resolveEarly && this.resolvePendingFade) {
      const resolve = this.resolvePendingFade;
      this.resolvePendingFade = null;
      resolve();
    } else {
      this.resolvePendingFade = null;
    }
  }
}

export function createHostAudioPlayer(providerType: MusicProviderType = 'local'): IHostAudioPlayer {
  if (providerType === 'spotify') {
    return new SpotifyWebPlaybackPlayer();
  }
  return new Html5AudioPlayer();
}
