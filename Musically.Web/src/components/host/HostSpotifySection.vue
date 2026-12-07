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
    <label class="form-label small text-secondary fw-semibold">Music Source</label>
    <div class="row g-2">
      <div class="col-12 col-sm-6">
        <button
          type="button"
          class="ms-choice-card"
          :class="{ 'ms-choice-card--active': providerTypeInput === 'local' }"
          :aria-pressed="providerTypeInput === 'local'"
          @click="providerTypeInput = 'local'"
        >
          <div class="fw-semibold small">Built-in Demo Pack</div>
          <div class="text-secondary mt-1" style="font-size: 0.78rem">
            Instant MP3 tracks via /media
          </div>
        </button>
      </div>
      <div class="col-12 col-sm-6">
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
          <div class="fw-semibold small">Spotify Premium</div>
          <div class="text-secondary mt-1" style="font-size: 0.78rem">
            {{ spotifyCardSubtitle }}
          </div>
        </button>
      </div>
    </div>

    <div v-if="providerTypeInput === 'spotify'" class="ms-subcard p-3 mt-2">
      <div v-if="spotifyConnected" class="d-flex flex-column gap-3">
        <div class="d-flex justify-content-between align-items-center flex-wrap gap-2">
          <span class="small fw-semibold text-success d-inline-flex align-items-center gap-2">
            <span class="ms-status-dot bg-success"></span>Spotify Connected
          </span>
          <button
            type="button"
            class="btn btn-sm btn-outline-danger"
            :disabled="disconnectingSpotify || busyAction"
            @click="emit('disconnect-spotify')"
          >
            <span v-if="disconnectingSpotify" class="spinner-border spinner-border-sm me-1"></span>
            Disconnect
          </button>
        </div>

        <div
          v-if="spotifyDrmAvailable === false"
          class="alert alert-warning py-2 px-3 mb-0 small"
        >
          Widevine DRM (EME) was not detected in this browser. Spotify Web Playback requires a
          supported desktop browser with DRM enabled.
        </div>

        <div>
          <div class="d-flex justify-content-between align-items-center mb-1">
            <label
              for="spotifyPlaylistSelect"
              class="form-label small text-secondary fw-semibold mb-0"
            >
              Playlist
            </label>
            <button
              type="button"
              class="btn btn-sm ms-btn-ghost py-0 px-2"
              :disabled="loadingSpotifyPlaylists || busyAction"
              @click="emit('refresh-spotify-playlists')"
            >
              <span
                v-if="loadingSpotifyPlaylists"
                class="spinner-border spinner-border-sm me-1"
              ></span>
              Refresh
            </button>
          </div>

          <div v-if="loadingSpotifyPlaylists" class="small text-secondary py-2">
            <span class="spinner-border spinner-border-sm me-2"></span>Loading playlists...
          </div>
          <div v-else-if="spotifyPlaylists.length === 0" class="small text-secondary py-2">
            No playlists found on this Spotify account yet.
          </div>
          <select
            v-else
            id="spotifyPlaylistSelect"
            v-model="selectedSpotifyPlaylistId"
            class="form-select bg-dark text-light border-secondary"
          >
            <option v-for="pl in spotifyPlaylists" :key="pl.id" :value="pl.id">
              {{ pl.name }} ({{ pl.trackCount }} tracks)
            </option>
          </select>
        </div>
      </div>

      <div v-else class="d-flex flex-column gap-2">
        <div class="small text-secondary">
          <template v-if="spotifyConfigured === false">
            Spotify OAuth is not configured on this server (set <code>SPOTIFY_CLIENT_ID</code> /
            <code>SPOTIFY_CLIENT_SECRET</code> and open via <code>http://127.0.0.1:8080</code> for
            local Spotify callbacks).
          </template>
          <template v-else>
            Connect your Spotify Premium account to host rooms using your playlists.
          </template>
        </div>

        <div>
          <button
            type="button"
            class="btn btn-success btn-sm fw-semibold"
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
