import { onScopeDispose } from 'vue';
import type { ShallowRef } from 'vue';
import { gameHubClient } from '@/services/gameHubClient';

export const RESUME_DEBOUNCE_MS = 1000;

export interface PlayerResumeResyncOptions {
  roomCode: ShallowRef<string | null>;
  joinedDisplayName: ShallowRef<string>;
  kickedMessage: ShallowRef<string | null>;
  reconnecting: ShallowRef<boolean>;
  playerSessionId: string;
}

/**
 * Registers debounced visibilitychange and pageshow listeners so mobile browsers
 * immediately resync countdown, masks, and solved state upon returning from sleep/app-switch.
 */
export function usePlayerResumeResync(options: PlayerResumeResyncOptions) {
  let lastResumeCheckAt = 0;
  let resumeResyncInFlight = false;
  let listenersAttached = false;

  async function resyncNow(): Promise<void> {
    if (typeof document !== 'undefined' && document.visibilityState === 'hidden') {
      return;
    }
    if (
      options.kickedMessage.value ||
      !options.roomCode.value ||
      !options.joinedDisplayName.value
    ) {
      return;
    }
    const now = Date.now();
    if (resumeResyncInFlight || now - lastResumeCheckAt < RESUME_DEBOUNCE_MS) {
      return;
    }
    lastResumeCheckAt = now;
    resumeResyncInFlight = true;
    try {
      await gameHubClient.player.joinRoomAsPlayer(
        options.roomCode.value,
        options.playerSessionId,
        options.joinedDisplayName.value,
      );
      options.reconnecting.value = false;
    } catch {
      // Leave state unchanged; SignalR automatic reconnect or next resume retries.
    } finally {
      resumeResyncInFlight = false;
    }
  }

  function onVisibilityOrPageShow(): void {
    void resyncNow();
  }

  function attachListeners(): void {
    if (listenersAttached || typeof document === 'undefined' || typeof window === 'undefined') {
      return;
    }
    document.addEventListener('visibilitychange', onVisibilityOrPageShow);
    window.addEventListener('pageshow', onVisibilityOrPageShow);
    listenersAttached = true;
  }

  function detachListeners(): void {
    if (!listenersAttached || typeof document === 'undefined' || typeof window === 'undefined') {
      return;
    }
    document.removeEventListener('visibilitychange', onVisibilityOrPageShow);
    window.removeEventListener('pageshow', onVisibilityOrPageShow);
    listenersAttached = false;
  }

  onScopeDispose(detachListeners);

  return {
    resyncNow,
    attachListeners,
    detachListeners,
  };
}
