import {
  DEFAULT_SPOTIFY_RETRY_DELAYS_MS,
  defaultGetSpotifySdkConstructor,
  defaultStartSpotifyPlayback,
  fetchSpotifyAccessToken,
  isDeviceNotFoundError,
  isSpotifyDrmSupported,
  waitMs,
} from '@/audio/spotify/spotifyApi';
import type {
  SpotifyPlaybackState,
  SpotifyPlayerOptions,
  SpotifySdkConstructor,
  SpotifySdkPlayer,
} from '@/audio/spotify/spotifyTypes';
import {
  AudioFadeController,
  DEFAULT_FADE_OUT_MS,
  type HostAudioCallbacks,
  type IHostAudioPlayer,
} from '@/audio/types';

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
  private readonly fadeController = new AudioFadeController();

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

  constructor(options: SpotifyPlayerOptions = {}) {
    const delay = options.delay ?? waitMs;
    const retryDelaysMs = options.retryDelaysMs ?? DEFAULT_SPOTIFY_RETRY_DELAYS_MS;
    this.fetchToken = options.fetchToken ?? fetchSpotifyAccessToken;
    this.getSdkConstructor = options.getSdkConstructor ?? defaultGetSpotifySdkConstructor;
    this.startRemotePlayback =
      options.startRemotePlayback ??
      ((deviceId, accessToken, playbackUri, positionMs) =>
        defaultStartSpotifyPlayback(
          deviceId,
          accessToken,
          playbackUri,
          positionMs,
          delay,
          retryDelaysMs,
        ));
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
    this.fadeController.cancel();
    const player = this.player;
    if (!player || this.isPaused || durationMs <= 0) {
      this.isPaused = true;
      void player?.pause();
      void player?.setVolume(1);
      return Promise.resolve();
    }

    return this.fadeController.startFade(
      durationMs,
      (progress) => {
        void player.setVolume(Math.max(0, 1 - progress));
      },
      (resolve) => {
        this.isPaused = true;
        void player.pause().finally(() => {
          void player.setVolume(1);
          resolve();
        });
      },
    );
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
    this.fadeController.cancel();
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
    } else if (
      wasPlaying &&
      state.paused &&
      state.position === 0 &&
      state.duration &&
      state.duration > 0
    ) {
      this.activeCallbacks?.onEnded?.();
    }
  }

  private async beginSpotifyTrack(
    playbackUri: string,
    targetPositionMs: number,
    callbacks: HostAudioCallbacks,
  ): Promise<void> {
    this.fadeController.cancel();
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

      const readyDeviceId = await this.waitForSdkReady(player, generation);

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

  private waitForSdkReady(player: SpotifySdkPlayer, generation: number): Promise<string> {
    return new Promise<string>((resolve, reject) => {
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
            reject(
              err instanceof Error ? err : new Error('Failed to connect Spotify Web Playback SDK player.'),
            );
          }
        },
      );
    });
  }
}
