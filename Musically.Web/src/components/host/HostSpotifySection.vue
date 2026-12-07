<script setup lang="ts">
import type { MusicProviderType, SpotifyPlaylistSummary } from '@/types/game';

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

const providerTypeInput = defineModel<MusicProviderType>('providerTypeInput', { required: true });
const selectedSpotifyPlaylistId = defineModel<string>('selectedSpotifyPlaylistId', {
  required: true,
});
</script>

<template>
  <div>
    <label class="form-label small text-secondary fw-semibold">Music Source</label>
    <div class="row g-2">
      <div class="col-12 col-sm-6">
        <button
          type="button"
          class="btn w-100 text-start p-3 border"
          :class="
            providerTypeInput === 'local'
              ? 'btn-outline-warning border-warning bg-warning bg-opacity-10 text-light'
              : 'btn-outline-secondary text-light'
          "
          @click="providerTypeInput = 'local'"
        >
          <div class="fw-semibold">
            <i class="bi bi-disc me-2 text-warning"></i>Built-in Demo Pack
          </div>
          <div class="small text-secondary mt-1">Instant MP3 tracks via /media</div>
        </button>
      </div>
      <div class="col-12 col-sm-6">
        <button
          type="button"
          class="btn w-100 text-start p-3 border"
          :class="
            providerTypeInput === 'spotify'
              ? 'btn-outline-success border-success bg-success bg-opacity-10 text-light'
              : 'btn-outline-secondary text-light'
          "
          @click="providerTypeInput = 'spotify'"
        >
          <div class="fw-semibold">
            <i class="bi bi-spotify me-2 text-success"></i>Spotify Premium
          </div>
          <div class="small text-secondary mt-1">Desktop browser Web Playback</div>
        </button>
      </div>
    </div>

    <div v-if="providerTypeInput === 'spotify'" class="ms-subcard p-3 mt-2">
      <div v-if="spotifyConnected" class="d-flex flex-column gap-3">
        <div class="d-flex justify-content-between align-items-center flex-wrap gap-2">
          <span class="badge text-bg-success px-2 py-1">
            <i class="bi bi-check-circle-fill me-1"></i>Spotify Connected
          </span>
          <button
            type="button"
            class="btn btn-sm btn-outline-danger"
            :disabled="disconnectingSpotify || busyAction"
            @click="emit('disconnect-spotify')"
          >
            <span v-if="disconnectingSpotify" class="spinner-border spinner-border-sm me-1"></span>
            <i v-else class="bi bi-link-45deg me-1"></i>Disconnect
          </button>
        </div>

        <div
          v-if="spotifyDrmAvailable === false"
          class="alert alert-warning py-2 px-3 mb-0 small"
        >
          <i class="bi bi-exclamation-triangle-fill me-1"></i>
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
              class="btn btn-sm btn-outline-light py-0 px-2"
              :disabled="loadingSpotifyPlaylists || busyAction"
              @click="emit('refresh-spotify-playlists')"
            >
              <span
                v-if="loadingSpotifyPlaylists"
                class="spinner-border spinner-border-sm me-1"
              ></span>
              <i v-else class="bi bi-arrow-clockwise me-1"></i>Refresh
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
            Spotify integration is not configured on this server yet.
          </template>
          <template v-else>
            Connect your Spotify Premium account to host rooms using your playlists.
          </template>
        </div>

        <div>
          <button
            type="button"
            class="btn btn-success fw-semibold"
            :disabled="busyAction || spotifyConfigured === false"
            @click="emit('connect-spotify')"
          >
            <i class="bi bi-spotify me-2"></i>Connect Spotify Premium
          </button>
        </div>
      </div>
    </div>
  </div>
</template>
