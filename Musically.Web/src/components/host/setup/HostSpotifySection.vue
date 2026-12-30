<script setup lang="ts">
import type { SpotifyPlaylistSummary } from '@/types/game';

defineProps<{
  spotifyConfigured: boolean | null;
  spotifyConnected: boolean | null;
  spotifyDrmAvailable: boolean | null;
  spotifyPlaylists: SpotifyPlaylistSummary[];
  loadingSpotifyPlaylists: boolean;
  disconnectingSpotify: boolean;
  busyAction: boolean;
}>();

const emit = defineEmits<{
  (e: 'connect-spotify'): void;
  (e: 'disconnect-spotify'): void;
  (e: 'refresh-spotify-playlists'): void;
}>();
</script>

<template>
  <div class="ms-subcard p-3">
    <div v-if="spotifyConnected" class="flex flex-col gap-2">
      <div class="flex justify-between items-center flex-wrap gap-2">
        <span class="text-xs font-semibold text-success inline-flex items-center gap-2">
          <span class="ms-status-dot bg-success"></span>
          <span>Spotify Connected &middot; Desktop Web Playback</span>
        </span>
        <div class="flex items-center gap-2">
          <button
            type="button"
            class="ms-btn ms-btn-sm ms-btn-ghost py-0.5 px-2 text-xs"
            :disabled="loadingSpotifyPlaylists || busyAction"
            @click="emit('refresh-spotify-playlists')"
          >
            <span v-if="loadingSpotifyPlaylists" class="ms-spinner w-3.5 h-3.5"></span>
            <span>Refresh</span>
          </button>
          <button
            type="button"
            class="ms-btn ms-btn-sm ms-btn-outline-danger"
            :disabled="disconnectingSpotify || busyAction"
            @click="emit('disconnect-spotify')"
          >
            <span v-if="disconnectingSpotify" class="ms-spinner w-3.5 h-3.5"></span>
            <span>Disconnect</span>
          </button>
        </div>
      </div>

      <div
        v-if="spotifyDrmAvailable === false"
        class="ms-alert ms-alert-warning py-2 px-3 mb-0 text-xs"
      >
        Widevine DRM (EME) was not detected in this browser. Spotify Web Playback requires a
        supported desktop browser with DRM enabled.
      </div>

      <div v-if="loadingSpotifyPlaylists" class="text-xs text-ink-muted py-1 flex items-center gap-2">
        <span class="ms-spinner w-3.5 h-3.5"></span>
        <span>Loading playlists...</span>
      </div>
      <div v-else-if="spotifyPlaylists.length === 0" class="text-xs text-ink-muted py-1">
        No playlists found on this Spotify account yet.
      </div>
    </div>

    <div v-else class="flex justify-between items-center flex-wrap gap-3">
      <div class="text-xs text-ink-muted flex-1 min-w-[14rem]">
        <div class="font-semibold text-ink mb-0.5">Spotify Premium</div>
        <template v-if="spotifyConfigured === false">
          Spotify OAuth is not configured on this server (set
          <code class="font-mono text-accent">SPOTIFY_CLIENT_ID</code> /
          <code class="font-mono text-accent">SPOTIFY_CLIENT_SECRET</code> and open via
          <code class="font-mono text-accent">http://127.0.0.1:8080</code> for local Spotify
          callbacks).
        </template>
        <template v-else>
          Connect your Spotify Premium account to assign your playlists per round below.
        </template>
      </div>

      <button
        type="button"
        class="ms-btn ms-btn-sm ms-btn-success shrink-0"
        :disabled="busyAction || spotifyConfigured === false"
        @click="emit('connect-spotify')"
      >
        Connect Spotify Premium
      </button>
    </div>
  </div>
</template>
