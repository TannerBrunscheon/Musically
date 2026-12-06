import { computed, ref } from 'vue';
import { defineStore } from 'pinia';
import type {
  AuthMeResponse,
  AuthUser,
  ClaimGuestResponse,
  LogoutResponse,
  PlayerStats,
  UserProfile,
} from '@/types/game';
import {
  fetchJson,
  getOrCreatePlayerSessionId,
  HttpError,
  isValidUuidV4,
} from '@/utils/sessionStorage';

/**
 * Validates that a return URL is strictly local (root-relative starting with `/`, never `//` or `/\`).
 */
export function normalizeLocalReturnUrl(returnUrl?: string): string {
  if (!returnUrl) {
    return '/';
  }

  const trimmed = returnUrl.trim();
  if (
    !trimmed.startsWith('/') ||
    trimmed.startsWith('//') ||
    trimmed.startsWith('/\\') ||
    trimmed.includes('\\')
  ) {
    return '/';
  }

  return trimmed;
}

function redirectBrowser(url: string): void {
  if (typeof globalThis.location?.assign === 'function') {
    globalThis.location.assign(url);
  }
}

export const useAuthStore = defineStore('auth', () => {
  const user = ref<AuthUser | null>(null);
  const profile = ref<UserProfile | null>(null);
  const stats = ref<PlayerStats | null>(null);
  const loading = ref(false);
  const initialized = ref(false);
  const error = ref<string | null>(null);

  let inFlightFetchMe: Promise<AuthUser | null> | null = null;

  const isAuthenticated = computed(() => user.value !== null);
  const displayName = computed(() => user.value?.displayName ?? null);
  const isAdmin = computed(() => user.value?.isAdmin ?? false);

  function clearAuthState(): void {
    user.value = null;
    profile.value = null;
    stats.value = null;
  }

  async function fetchMe(force = false): Promise<AuthUser | null> {
    if (inFlightFetchMe && !force) {
      return inFlightFetchMe;
    }

    const request = (async () => {
      loading.value = true;
      error.value = null;
      try {
        const response = await fetchJson<AuthMeResponse>('/api/auth/me');
        if (response.authenticated) {
          const authUser: AuthUser = {
            userId: response.userId,
            displayName: response.displayName,
            avatarUrl: response.avatarUrl,
            isAdmin: response.isAdmin,
          };
          user.value = authUser;
          return authUser;
        }

        clearAuthState();
        return null;
      } catch (err) {
        clearAuthState();
        error.value = err instanceof Error ? err.message : 'Failed to check auth session.';
        return null;
      } finally {
        loading.value = false;
        initialized.value = true;
        inFlightFetchMe = null;
      }
    })();

    inFlightFetchMe = request;
    return request;
  }

  function login(returnUrl = '/'): void {
    const safeReturnUrl = normalizeLocalReturnUrl(returnUrl);
    redirectBrowser(`/api/auth/login?returnUrl=${encodeURIComponent(safeReturnUrl)}`);
  }

  async function logout(onBeforeRedirect?: () => Promise<void> | void): Promise<void> {
    loading.value = true;
    error.value = null;
    let endSessionUrl: string | null = null;

    try {
      const response = await fetchJson<LogoutResponse>('/api/auth/logout', {
        method: 'POST',
      });
      endSessionUrl = response?.endSessionUrl ?? null;
    } catch (err) {
      if (!(err instanceof HttpError && err.status === 401)) {
        error.value = err instanceof Error ? err.message : 'Failed to sign out.';
        throw err;
      }
    } finally {
      clearAuthState();
      initialized.value = true;
      loading.value = false;
      await onBeforeRedirect?.();
    }

    if (endSessionUrl) {
      redirectBrowser(endSessionUrl);
    }
  }

  async function fetchProfile(): Promise<UserProfile> {
    loading.value = true;
    error.value = null;
    try {
      const fetched = await fetchJson<UserProfile>('/api/profile/me');
      profile.value = fetched;
      if (user.value) {
        user.value = {
          ...user.value,
          userId: fetched.userId,
          displayName: fetched.displayName,
          avatarUrl: fetched.avatarUrl,
          isAdmin: fetched.isAdmin,
        };
      }
      return fetched;
    } catch (err) {
      error.value = err instanceof Error ? err.message : 'Failed to load profile.';
      throw err;
    } finally {
      loading.value = false;
    }
  }

  async function updateProfile(nextDisplayName: string): Promise<UserProfile> {
    const trimmed = nextDisplayName.trim();
    if (trimmed.length < 1 || trimmed.length > 40) {
      throw new Error('Display name must be between 1 and 40 characters.');
    }

    loading.value = true;
    error.value = null;
    try {
      const updated = await fetchJson<UserProfile>('/api/profile/me', {
        method: 'PATCH',
        body: JSON.stringify({ displayName: trimmed }),
      });
      profile.value = updated;
      if (user.value) {
        user.value = {
          ...user.value,
          displayName: updated.displayName,
          avatarUrl: updated.avatarUrl,
          isAdmin: updated.isAdmin,
        };
      }
      return updated;
    } catch (err) {
      error.value = err instanceof Error ? err.message : 'Failed to update profile.';
      throw err;
    } finally {
      loading.value = false;
    }
  }

  async function fetchStats(): Promise<PlayerStats> {
    loading.value = true;
    error.value = null;
    try {
      const fetched = await fetchJson<PlayerStats>('/api/profile/me/stats');
      stats.value = fetched;
      return fetched;
    } catch (err) {
      error.value = err instanceof Error ? err.message : 'Failed to load player stats.';
      throw err;
    } finally {
      loading.value = false;
    }
  }

  async function claimGuest(
    playerSessionId?: string,
    adoptGuestDisplayName = false,
  ): Promise<ClaimGuestResponse> {
    const candidate = (playerSessionId ?? getOrCreatePlayerSessionId()).trim().toLowerCase();
    if (!isValidUuidV4(candidate)) {
      throw new Error('Player session ID must be a valid UUIDv4.');
    }

    loading.value = true;
    error.value = null;
    try {
      const response = await fetchJson<ClaimGuestResponse>('/api/profile/claim-guest', {
        method: 'POST',
        body: JSON.stringify(
          adoptGuestDisplayName
            ? { playerSessionId: candidate, adoptGuestDisplayName: true }
            : { playerSessionId: candidate },
        ),
      });
      if (response.displayName && user.value) {
        user.value = {
          ...user.value,
          displayName: response.displayName,
        };
      }
      if (response.displayName && profile.value) {
        profile.value = {
          ...profile.value,
          displayName: response.displayName,
        };
      }
      return response;
    } catch (err) {
      error.value = err instanceof Error ? err.message : 'Failed to claim guest history.';
      throw err;
    } finally {
      loading.value = false;
    }
  }

  return {
    user,
    profile,
    stats,
    loading,
    initialized,
    error,
    isAuthenticated,
    displayName,
    isAdmin,
    clearAuthState,
    fetchMe,
    login,
    logout,
    fetchProfile,
    updateProfile,
    fetchStats,
    claimGuest,
  };
});
