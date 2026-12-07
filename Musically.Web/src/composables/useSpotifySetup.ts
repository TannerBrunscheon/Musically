import { ref, type Ref } from 'vue';
import type { RouteLocationNormalizedLoaded } from 'vue-router';
import { isSpotifyDrmSupported } from '@/audio/HostAudioPlayer';
import { normalizeLocalReturnUrl, type useAuthStore } from '@/stores/useAuthStore';
import type { MusicProviderInfo, MusicProviderType, SpotifyPlaylistSummary } from '@/types/game';
import { fetchJson } from '@/utils/sessionStorage';

type AuthStore = ReturnType<typeof useAuthStore>;

function getSingleQueryParam(value: unknown): string | null {
  if (typeof value === 'string') {
    return value;
  }
  if (Array.isArray(value) && typeof value[0] === 'string') {
    return value[0];
  }
  return null;
}

function formatSpotifyErrorMessage(code: string): string {
  switch (code.trim()) {
    case 'access_denied':
      return 'Spotify authorization was cancelled. Connect Spotify Premium to host with Spotify.';
    case 'invalid_state':
    case 'expired_state':
    case 'state_mismatch':
    case 'invalid_oauth_state':
      return 'Spotify sign-in session expired. Please try connecting Spotify again.';
    case 'not_configured':
    case 'auth_not_configured':
    case 'spotify_not_configured':
      return 'Spotify OAuth is not configured on this server yet.';
    case 'spotify_not_premium':
      return 'Spotify Premium is required to host games with Spotify Web Playback.';
    case 'token_exchange_failed':
    case 'token_response_invalid':
    case 'profile_lookup_failed':
    case 'profile_response_invalid':
    case 'oauth_failed':
      return 'Unable to complete Spotify sign-in. Please try again.';
    default:
      return 'Unable to link Spotify account. Please try again.';
  }
}

export function useSpotifySetup(
  route: RouteLocationNormalizedLoaded,
  authStore: AuthStore,
  providerTypeInput: Ref<MusicProviderType>,
  clearErrorMessage: () => void,
) {
  const spotifyConfigured = ref<boolean | null>(null);
  const spotifyConnected = ref<boolean | null>(null);
  const spotifyDrmAvailable = ref<boolean | null>(null);
  const spotifyPlaylists = ref<SpotifyPlaylistSummary[]>([]);
  const selectedSpotifyPlaylistId = ref('');
  const loadingSpotifyPlaylists = ref(false);
  const disconnectingSpotify = ref(false);
  const spotifyBannerSuccess = ref<string | null>(null);
  const spotifyBannerError = ref<string | null>(null);

  function syncSpotifyQueryBanners(): void {
    const connectedParam = getSingleQueryParam(route.query.spotifyConnected);
    const errorParam = getSingleQueryParam(route.query.spotifyError);

    if (connectedParam === '1' || connectedParam === 'true') {
      spotifyBannerSuccess.value =
        'Spotify Premium connected! Select a playlist below to host a game.';
      spotifyBannerError.value = null;
      providerTypeInput.value = 'spotify';
    }

    if (errorParam) {
      spotifyBannerError.value = formatSpotifyErrorMessage(errorParam);
      spotifyBannerSuccess.value = null;
      providerTypeInput.value = 'spotify';
    }
  }

  function handleConnectSpotify(): void {
    const returnUrl = normalizeLocalReturnUrl('/host');
    const connectUrl = `/api/music/spotify/connect?returnUrl=${encodeURIComponent(returnUrl)}`;
    if (typeof globalThis.location?.assign === 'function') {
      globalThis.location.assign(connectUrl);
    }
  }

  async function fetchSpotifyPlaylists(): Promise<void> {
    if (!authStore.isAuthenticated || !spotifyConnected.value) {
      spotifyPlaylists.value = [];
      selectedSpotifyPlaylistId.value = '';
      return;
    }

    loadingSpotifyPlaylists.value = true;
    try {
      const playlists = await fetchJson<SpotifyPlaylistSummary[]>('/api/music/spotify/playlists');
      const normalized = Array.isArray(playlists) ? playlists : [];
      spotifyPlaylists.value = normalized;
      if (
        normalized.length > 0 &&
        !normalized.some((playlist) => playlist.id === selectedSpotifyPlaylistId.value)
      ) {
        selectedSpotifyPlaylistId.value = normalized[0]!.id;
      } else if (normalized.length === 0) {
        selectedSpotifyPlaylistId.value = '';
      }
    } catch (err) {
      spotifyPlaylists.value = [];
      selectedSpotifyPlaylistId.value = '';
      spotifyBannerError.value =
        err instanceof Error ? err.message : 'Unable to load your Spotify playlists.';
    } finally {
      loadingSpotifyPlaylists.value = false;
    }
  }

  async function handleDisconnectSpotify(): Promise<void> {
    disconnectingSpotify.value = true;
    clearErrorMessage();
    spotifyBannerSuccess.value = null;
    spotifyBannerError.value = null;

    try {
      await fetchJson<unknown>('/api/music/spotify/disconnect', {
        method: 'DELETE',
      });
      spotifyConnected.value = false;
      spotifyPlaylists.value = [];
      selectedSpotifyPlaylistId.value = '';
      spotifyBannerSuccess.value = 'Spotify account disconnected.';
    } catch (err) {
      spotifyBannerError.value =
        err instanceof Error ? err.message : 'Failed to disconnect Spotify account.';
    } finally {
      disconnectingSpotify.value = false;
    }
  }

  async function probeMusicProviders(): Promise<void> {
    try {
      const providers = await fetchJson<MusicProviderInfo[]>('/api/music/providers');
      const spotify = Array.isArray(providers)
        ? providers.find((p) => p.providerType === 'spotify')
        : undefined;
      spotifyConfigured.value = Boolean(spotify?.configured);
      spotifyConnected.value = Boolean(spotify?.connected);
    } catch {
      spotifyConfigured.value = false;
      spotifyConnected.value = false;
    }

    if (spotifyConnected.value && authStore.isAuthenticated) {
      await fetchSpotifyPlaylists();
    } else {
      spotifyPlaylists.value = [];
      selectedSpotifyPlaylistId.value = '';
    }

    try {
      spotifyDrmAvailable.value = await isSpotifyDrmSupported();
    } catch {
      spotifyDrmAvailable.value = false;
    }
  }

  return {
    spotifyConfigured,
    spotifyConnected,
    spotifyDrmAvailable,
    spotifyPlaylists,
    selectedSpotifyPlaylistId,
    loadingSpotifyPlaylists,
    disconnectingSpotify,
    spotifyBannerSuccess,
    spotifyBannerError,
    syncSpotifyQueryBanners,
    handleConnectSpotify,
    fetchSpotifyPlaylists,
    handleDisconnectSpotify,
    probeMusicProviders,
  };
}
