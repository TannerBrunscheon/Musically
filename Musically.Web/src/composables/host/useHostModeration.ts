import { shallowRef, type DeepReadonly, type Ref } from 'vue';
import { type GameHubClient, gameHubClient } from '@/services/gameHubClient';
import type { ModerationRosterPageDto } from '@/types/game';

export const MODERATION_PAGE_SIZE = 20;

export interface UseHostModerationOptions {
  roomCode: DeepReadonly<Ref<string | null>>;
  requireHostToken: () => string;
  hub?: GameHubClient;
}

/**
 * Manages the Host's searchable/paginated live player moderation roster,
 * public-ID round score adjustments, and kick actions.
 */
export function useHostModeration(options: UseHostModerationOptions) {
  const hub = options.hub ?? gameHubClient;
  const moderationRoster = shallowRef<ModerationRosterPageDto | null>(null);
  const moderationSearch = shallowRef('');
  const moderationPage = shallowRef(1);
  const moderationLoading = shallowRef(false);
  const moderationBusy = shallowRef(false);
  const moderationError = shallowRef<string | null>(null);

  function resetModeration(): void {
    moderationRoster.value = null;
    moderationSearch.value = '';
    moderationPage.value = 1;
    moderationLoading.value = false;
    moderationBusy.value = false;
    moderationError.value = null;
  }

  async function loadModerationRoster(targetPage?: number, searchOverride?: string): Promise<void> {
    const code = options.roomCode.value;
    if (!code) {
      return;
    }

    if (searchOverride !== undefined) {
      moderationSearch.value = searchOverride;
    }
    const pageToLoad = Math.max(1, targetPage ?? moderationPage.value);
    moderationLoading.value = true;
    moderationError.value = null;
    try {
      const result = await hub.moderation.getModerationRoster(
        code,
        options.requireHostToken(),
        moderationSearch.value.trim() || null,
        pageToLoad,
        MODERATION_PAGE_SIZE,
      );
      moderationRoster.value = result;
      moderationPage.value = result.page;
    } catch (err) {
      moderationError.value =
        err instanceof Error ? err.message : 'Unable to load player moderation roster.';
    } finally {
      moderationLoading.value = false;
    }
  }

  async function runModerationAction(
    fallbackError: string,
    operation: (roomCode: string, hostToken: string) => Promise<void>,
  ): Promise<boolean> {
    const code = options.roomCode.value;
    if (!code) {
      return false;
    }
    moderationBusy.value = true;
    moderationError.value = null;
    try {
      await operation(code, options.requireHostToken());
      await loadModerationRoster(moderationPage.value);
      return true;
    } catch (err) {
      moderationError.value = err instanceof Error ? err.message : fallbackError;
      return false;
    } finally {
      moderationBusy.value = false;
    }
  }

  function adjustPlayerScore(
    playerId: string,
    gameRoundNumber: number,
    deltaPoints: number,
    reason?: string | null,
  ): Promise<boolean> {
    return runModerationAction('Unable to adjust player score.', async (code, token) => {
      await hub.moderation.adjustPlayerScore(
        code,
        token,
        playerId,
        gameRoundNumber,
        deltaPoints,
        reason?.trim() || null,
      );
    });
  }

  function kickPlayer(playerId: string, reason?: string | null): Promise<boolean> {
    return runModerationAction('Unable to kick player.', (code, token) =>
      hub.moderation.kickPlayer(code, token, playerId, reason?.trim() || null),
    );
  }

  return {
    moderationRoster,
    moderationSearch,
    moderationPage,
    moderationLoading,
    moderationBusy,
    moderationError,
    resetModeration,
    loadModerationRoster,
    adjustPlayerScore,
    kickPlayer,
  };
}
