import { shallowRef } from 'vue';
import type { MusicProviderInfo, SpotifyPlaylistSummary } from '@/types/game';
import { fetchJson } from '@/utils/sessionStorage';

/**
 * Lazily loads Spotify connection availability and the Host's Spotify playlists
 * once per authenticated session for Queue Editor playlist switching.
 */
export function useQueueSpotifyPlaylists(isAuthenticated: () => boolean) {
  const spotifyConnectedForQueue = shallowRef(false);
  const spotifyPlaylistsForQueue = shallowRef<SpotifyPlaylistSummary[]>([]);
  let loadedQueuePlaylists = false;

  async function ensureQueuePlaylistsLoaded(): Promise<void> {
    if (loadedQueuePlaylists || !isAuthenticated()) {
      return;
    }
    loadedQueuePlaylists = true;
    try {
      const providers = await fetchJson<MusicProviderInfo[]>('/api/music/providers');
      const spotify = providers.find((p) => p.providerType === 'spotify');
      spotifyConnectedForQueue.value = Boolean(spotify?.configured && spotify?.connected);
      if (spotifyConnectedForQueue.value) {
        spotifyPlaylistsForQueue.value = await fetchJson<SpotifyPlaylistSummary[]>(
          '/api/music/spotify/playlists',
        );
      }
    } catch {
      spotifyConnectedForQueue.value = false;
      spotifyPlaylistsForQueue.value = [];
    }
  }

  return {
    spotifyConnectedForQueue,
    spotifyPlaylistsForQueue,
    ensureQueuePlaylistsLoaded,
  };
}
