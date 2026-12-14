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

const FADE_TICK_MS = 16;

/**
 * Coordinates interval-driven volume fade-outs with safe early cancellation so neither
 * HTML5 nor Spotify playback leaks timers or unresolved fade promises on skip/dispose.
 */
export class AudioFadeController {
  private timerId: ReturnType<typeof setInterval> | null = null;
  private resolvePending: (() => void) | null = null;

  startFade(
    durationMs: number,
    onProgress: (progress: number) => void,
    onComplete: (resolve: () => void) => void,
  ): Promise<void> {
    this.cancel();
    const startedAt = Date.now();
    return new Promise<void>((resolve) => {
      this.resolvePending = resolve;
      this.timerId = setInterval(() => {
        const elapsed = Date.now() - startedAt;
        const progress = Math.min(1, elapsed / durationMs);
        onProgress(progress);

        if (progress >= 1) {
          this.cancel(false);
          onComplete(resolve);
        }
      }, FADE_TICK_MS);
    });
  }

  cancel(resolveEarly = true): void {
    if (this.timerId !== null) {
      clearInterval(this.timerId);
      this.timerId = null;
    }

    if (resolveEarly && this.resolvePending) {
      const resolve = this.resolvePending;
      this.resolvePending = null;
      resolve();
    } else {
      this.resolvePending = null;
    }
  }
}
