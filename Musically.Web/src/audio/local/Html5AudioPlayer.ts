import type { SinkSelectableAudioElement } from '@/audio/audioDevices';
import {
  AudioFadeController,
  DEFAULT_FADE_OUT_MS,
  type HostAudioCallbacks,
  type IHostAudioPlayer,
} from '@/audio/types';

// Valid 10 ms (441 samples @ 44.1 kHz 16-bit mono) silent PCM WAV used solely to bless
// an HTMLAudioElement during a user gesture (Firefox rejects 0-sample WAV data chunks).
export const SILENT_WAV_DATA_URI =
  'data:audio/wav;base64,UklGRpYDAABXQVZFZm10IBAAAAABAAEARKwAAIhYAQACABAAZGF0YXIDAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=';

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
  private readonly fadeController = new AudioFadeController();
  private audio: HTMLAudioElement | null = null;
  private preferredSinkId: string | null = null;
  private startOffsetMs = 0;
  private activePlaybackToken = 0;
  private cleanupListeners: (() => void) | null = null;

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
    this.fadeController.cancel();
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

    return this.fadeController.startFade(
      durationMs,
      (progress) => {
        audio.volume = Math.max(0, initialVolume * (1 - progress));
      },
      (resolve) => {
        audio.pause();
        audio.currentTime = 0;
        audio.volume = 1;
        resolve();
      },
    );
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
    this.fadeController.cancel();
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
    this.fadeController.cancel();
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
}
