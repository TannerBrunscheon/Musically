<script setup lang="ts">
import { computed } from 'vue';
import type { MusicProviderType, SpotifyPlaylistSummary } from '@/types/game';

const props = defineProps<{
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

const providerTypeInput = defineModel<MusicProviderType>('providerTypeInput', { required: true });
const selectedSpotifyPlaylistId = defineModel<string>('selectedSpotifyPlaylistId', {
  required: true,
});

const spotifyCardSubtitle = computed(() => {
  if (props.spotifyConfigured === false) {
    return 'Not configured on server';
  }
  if (props.spotifyConnected) {
    return 'Connected · Desktop Web Playback';
  }
  return 'Connect your Spotify account';
});
</script>

<template>
  <div>
    <label class="block text-xs text-ink-muted font-semibold mb-1.5">Music Source</label>
    <div class="grid grid-cols-1 sm:grid-cols-2 gap-2">
      <button
        type="button"
        class="ms-choice-card"
        :class="{ 'ms-choice-card--active': providerTypeInput === 'local' }"
        :aria-pressed="providerTypeInput === 'local'"
        @click="providerTypeInput = 'local'"
      >
        <div class="font-semibold text-xs">Built-in Demo Pack</div>
        <div class="text-ink-muted mt-1 text-[0.78rem]">
          Instant MP3 tracks via /media
        </div>
      </button>
      <button
        type="button"
        class="ms-choice-card"
        :class="{
          'ms-choice-card--active-success': providerTypeInput === 'spotify',
          'ms-choice-card--muted': spotifyConfigured === false,
        }"
        :aria-pressed="providerTypeInput === 'spotify'"
        @click="providerTypeInput = 'spotify'"
      >
        <div class="font-semibold text-xs">Spotify Premium</div>
        <div class="text-ink-muted mt-1 text-[0.78rem]">
          {{ spotifyCardSubtitle }}
        </div>
      </button>
    </div>

    <div v-if="providerTypeInput === 'spotify'" class="ms-subcard p-3 mt-2">
      <div v-if="spotifyConnected" class="flex flex-col gap-3">
        <div class="flex justify-between items-center flex-wrap gap-2">
          <span class="text-xs font-semibold text-success inline-flex items-center gap-2">
            <span class="ms-status-dot bg-success"></span>Spotify Connected
          </span>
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

        <div
          v-if="spotifyDrmAvailable === false"
          class="ms-alert ms-alert-warning py-2 px-3 mb-0 text-xs"
        >
          Widevine DRM (EME) was not detected in this browser. Spotify Web Playback requires a
          supported desktop browser with DRM enabled.
        </div>

        <div>
          <div class="flex justify-between items-center mb-1">
            <label
              for="spotifyPlaylistSelect"
              class="text-xs text-ink-muted font-semibold mb-0"
            >
              Playlist
            </label>
            <button
              type="button"
              class="ms-btn ms-btn-sm ms-btn-ghost py-0.5 px-2 text-xs"
              :disabled="loadingSpotifyPlaylists || busyAction"
              @click="emit('refresh-spotify-playlists')"
            >
              <span
                v-if="loadingSpotifyPlaylists"
                class="ms-spinner w-3.5 h-3.5"
              ></span>
              <span>Refresh</span>
            </button>
          </div>

          <div v-if="loadingSpotifyPlaylists" class="text-xs text-ink-muted py-2 flex items-center gap-2">
            <span class="ms-spinner w-3.5 h-3.5"></span>
            <span>Loading playlists...</span>
          </div>
          <div v-else-if="spotifyPlaylists.length === 0" class="text-xs text-ink-muted py-2">
            No playlists found on this Spotify account yet.
          </div>
          <select
            v-else
            id="spotifyPlaylistSelect"
            v-model="selectedSpotifyPlaylistId"
            class="ms-select"
          >
            <option v-for="pl in spotifyPlaylists" :key="pl.id" :value="pl.id">
              {{ pl.name }} ({{ pl.trackCount }} tracks)
            </option>
          </select>
        </div>
      </div>

      <div v-else class="flex flex-col gap-2">
        <div class="text-xs text-ink-muted">
          <template v-if="spotifyConfigured === false">
            Spotify OAuth is not configured on this server (set <code class="font-mono text-accent">SPOTIFY_CLIENT_ID</code> /
            <code class="font-mono text-accent">SPOTIFY_CLIENT_SECRET</code> and open via <code class="font-mono text-accent">http://127.0.0.1:8080</code> for
            local Spotify callbacks).
          </template>
          <template v-else>
            Connect your Spotify Premium account to host rooms using your playlists.
          </template>
        </div>

        <div>
          <button
            type="button"
            class="ms-btn ms-btn-sm ms-btn-success"
            :disabled="busyAction || spotifyConfigured === false"
            @click="emit('connect-spotify')"
          >
            Connect Spotify Premium
          </button>
        </div>
      </div>
    </div>
  </div>
</template>
