import { computed, onScopeDispose, shallowRef, type Ref } from 'vue';
import type { GameHubClient } from '@/services/gameHubClient';
import {
  buildStageDisplayUrl,
  getDisplayToken,
  setDisplayToken,
} from '@/utils/sessionStorage';

export interface UseStageLinkOptions {
  hub: GameHubClient;
  roomCode: Ref<string | null>;
  requireHostToken: () => string;
  setBusyAction: (busy: boolean) => void;
  setErrorMessage: (message: string | null) => void;
}

/**
 * Owns Stage Display token management, Stage/Player URL formatting, clipboard copy timers,
 * and display-link rotation cleanly separated from round transport logic.
 */
export function useStageLink(options: UseStageLinkOptions) {
  const displayToken = shallowRef<string | null>(null);
  const copiedStageLink = shallowRef(false);
  const copiedJoinLink = shallowRef(false);

  let stageCopyTimerId: ReturnType<typeof setTimeout> | null = null;
  let joinCopyTimerId: ReturnType<typeof setTimeout> | null = null;

  const joinUrl = computed(() => {
    if (!options.roomCode.value) {
      return '';
    }
    const origin = typeof window !== 'undefined' ? window.location.origin : '';
    return `${origin}/play/${options.roomCode.value}`;
  });

  const stageUrl = computed(() => {
    if (!options.roomCode.value || !displayToken.value) {
      return '';
    }
    const origin = typeof window !== 'undefined' ? window.location.origin : '';
    return buildStageDisplayUrl(origin, options.roomCode.value, displayToken.value);
  });

  function applyDisplayToken(code: string, token: string | null): void {
    if (token) {
      displayToken.value = token;
      setDisplayToken(code, token);
      return;
    }
    const cached = getDisplayToken(code);
    if (cached) {
      displayToken.value = cached;
    }
  }

  async function ensureDisplayToken(): Promise<string | null> {
    if (!options.roomCode.value) {
      return null;
    }
    if (displayToken.value) {
      return displayToken.value;
    }
    const cached = getDisplayToken(options.roomCode.value);
    if (cached) {
      displayToken.value = cached;
      return cached;
    }
    try {
      const result = await options.hub.host.getDisplayToken(
        options.roomCode.value,
        options.requireHostToken(),
      );
      displayToken.value = result.displayToken;
      setDisplayToken(result.roomCode, result.displayToken);
      return result.displayToken;
    } catch {
      return null;
    }
  }

  async function openStageDisplay(): Promise<void> {
    options.setErrorMessage(null);
    const token = await ensureDisplayToken();
    if (!token || !stageUrl.value) {
      options.setErrorMessage('Unable to resolve Stage Display link for this room.');
      return;
    }
    if (typeof window !== 'undefined') {
      window.open(stageUrl.value, '_blank', 'noopener');
    }
  }

  async function copyStageLink(): Promise<void> {
    const token = await ensureDisplayToken();
    if (!token || !stageUrl.value || !navigator.clipboard?.writeText) {
      options.setErrorMessage('Unable to copy Stage Display link automatically.');
      return;
    }
    try {
      await navigator.clipboard.writeText(stageUrl.value);
      copiedStageLink.value = true;
      if (stageCopyTimerId !== null) {
        clearTimeout(stageCopyTimerId);
      }
      stageCopyTimerId = setTimeout(() => {
        copiedStageLink.value = false;
        stageCopyTimerId = null;
      }, 2000);
    } catch {
      options.setErrorMessage('Unable to copy Stage Display link automatically.');
    }
  }

  async function copyJoinLink(): Promise<void> {
    if (!joinUrl.value || !navigator.clipboard?.writeText) {
      return;
    }
    try {
      await navigator.clipboard.writeText(joinUrl.value);
      copiedJoinLink.value = true;
      if (joinCopyTimerId !== null) {
        clearTimeout(joinCopyTimerId);
      }
      joinCopyTimerId = setTimeout(() => {
        copiedJoinLink.value = false;
        joinCopyTimerId = null;
      }, 2000);
    } catch {
      options.setErrorMessage(
        'Unable to copy link automatically. Share the room code directly.',
      );
    }
  }

  async function handleRegenerateDisplayLink(): Promise<void> {
    if (!options.roomCode.value) {
      return;
    }
    options.setBusyAction(true);
    options.setErrorMessage(null);
    try {
      const result = await options.hub.host.regenerateDisplayToken(
        options.roomCode.value,
        options.requireHostToken(),
      );
      displayToken.value = result.displayToken;
      setDisplayToken(result.roomCode, result.displayToken);
    } catch (err) {
      options.setErrorMessage(
        err instanceof Error ? err.message : 'Unable to regenerate Stage Display link.',
      );
    } finally {
      options.setBusyAction(false);
    }
  }

  function resetStageLink(): void {
    displayToken.value = null;
    copiedStageLink.value = false;
    copiedJoinLink.value = false;
  }

  onScopeDispose(() => {
    if (stageCopyTimerId !== null) {
      clearTimeout(stageCopyTimerId);
      stageCopyTimerId = null;
    }
    if (joinCopyTimerId !== null) {
      clearTimeout(joinCopyTimerId);
      joinCopyTimerId = null;
    }
  });

  return {
    displayToken,
    joinUrl,
    stageUrl,
    copiedStageLink,
    copiedJoinLink,
    applyDisplayToken,
    ensureDisplayToken,
    openStageDisplay,
    copyStageLink,
    copyJoinLink,
    handleRegenerateDisplayLink,
    resetStageLink,
  };
}
