import { ref } from 'vue';
import type { useAuthStore } from '@/stores/useAuthStore';
import { HttpError } from '@/utils/sessionStorage';

type AuthStore = ReturnType<typeof useAuthStore>;

export const PENDING_GUEST_CLAIM_KEY = 'musically.pendingGuestClaim';

/**
 * Coordinates claiming anonymous guest session stats to an authenticated Logto user account.
 */
export function useGuestClaim(
  authStore: AuthStore,
  playerSessionId: string,
  onAdoptedDisplayName?: (displayName: string) => void,
) {
  const claimingStats = ref(false);
  const claimResultMessage = ref<string | null>(null);
  const claimErrorMessage = ref<string | null>(null);

  function startSignUpAndClaim(returnUrl: string): void {
    try {
      globalThis.sessionStorage?.setItem(PENDING_GUEST_CLAIM_KEY, 'true');
    } catch {
      // Ignore storage quota errors.
    }
    authStore.login(returnUrl || '/play');
  }

  async function claimGuestStats(adoptGuestDisplayName = false): Promise<void> {
    claimingStats.value = true;
    claimResultMessage.value = null;
    claimErrorMessage.value = null;

    try {
      const res = await authStore.claimGuest(playerSessionId, adoptGuestDisplayName);
      if (res.displayName && onAdoptedDisplayName) {
        onAdoptedDisplayName(res.displayName);
      }
      claimResultMessage.value = res.displayName
        ? `Saved username '${res.displayName}' and claimed ${res.claimedRooms} room(s) and ${res.claimedRoundResults} round result(s) to your profile.`
        : `Claimed ${res.claimedRooms} room(s) and ${res.claimedRoundResults} round result(s) to your profile.`;
    } catch (err) {
      if (err instanceof HttpError && err.status === 429) {
        claimErrorMessage.value = 'Rate limit reached — please wait a minute before retrying.';
      } else {
        claimErrorMessage.value =
          err instanceof Error ? err.message : 'Unable to claim guest stats.';
      }
    } finally {
      claimingStats.value = false;
    }
  }

  function resetClaimMessages(): void {
    claimResultMessage.value = null;
    claimErrorMessage.value = null;
  }

  return {
    claimingStats,
    claimResultMessage,
    claimErrorMessage,
    startSignUpAndClaim,
    claimGuestStats,
    resetClaimMessages,
  };
}
