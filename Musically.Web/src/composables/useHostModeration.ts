import { ref, shallowRef, type Ref } from 'vue';
import { gameHubClient } from '@/services/gameHubClient';
import type { ModerationRosterPageDto } from '@/types/game';

export const MODERATION_PAGE_SIZE = 20;

export interface UseHostModerationOptions {
  roomCode: Ref<string | null>;
  requireHostToken: () => string;
}

/**
 * Manages the Host's searchable/paginated live player moderation roster,
 * public-ID round score adjustments, and kick actions.
 */
export function useHostModeration(options: UseHostModerationOptions) {
  const moderationRoster = shallowRef<ModerationRosterPageDto | null>(null);
  const moderationSearch = ref('');
  const moderationPage = ref(1);
  const moderationLoading = ref(false);
  const moderationBusy = ref(false);
  const moderationError = ref<string | null>(null);

  function resetModeration(): void {
    moderationRoster.value = null;
    moderationSearch.value = '';
    moderationPage.value = 1;
    moderationLoading.value = false;
    moderationBusy.value = false;
    moderationError.value = null;
  }

  async function loadModerationRoster(targetPage?: number, searchOverride?: string): Promise<void> {
    if (!options.roomCode.value) {
      return;
    }

    if (searchOverride !== undefined) {
      moderationSearch.value = searchOverride;
    }
    const pageToLoad = Math.max(1, targetPage ?? moderationPage.value);
    moderationLoading.value = true;
    moderationError.value = null;
    try {
      const result = await gameHubClient.getModerationRoster(
        options.roomCode.value,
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

  async function adjustPlayerScore(
    playerId: string,
    gameRoundNumber: number,
    deltaPoints: number,
    reason?: string | null,
  ): Promise<boolean> {
    if (!options.roomCode.value) {
      return false;
    }
    moderationBusy.value = true;
    moderationError.value = null;
    try {
      await gameHubClient.adjustPlayerScore(
        options.roomCode.value,
        options.requireHostToken(),
        playerId,
        gameRoundNumber,
        deltaPoints,
        reason?.trim() || null,
      );
      await loadModerationRoster(moderationPage.value);
      return true;
    } catch (err) {
      moderationError.value =
        err instanceof Error ? err.message : 'Unable to adjust player score.';
      return false;
    } finally {
      moderationBusy.value = false;
    }
  }

  async function kickPlayer(playerId: string, reason?: string | null): Promise<boolean> {
    if (!options.roomCode.value) {
      return false;
    }
    moderationBusy.value = true;
    moderationError.value = null;
    try {
      await gameHubClient.kickPlayer(
        options.roomCode.value,
        options.requireHostToken(),
        playerId,
        reason?.trim() || null,
      );
      await loadModerationRoster(moderationPage.value);
      return true;
    } catch (err) {
      moderationError.value = err instanceof Error ? err.message : 'Unable to kick player.';
      return false;
    } finally {
      moderationBusy.value = false;
    }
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
