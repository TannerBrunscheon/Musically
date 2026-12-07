<script setup lang="ts">
import HostPerRoundPlaylists from '@/components/host/HostPerRoundPlaylists.vue';
import HostSpotifySection from '@/components/host/HostSpotifySection.vue';
import type { PerRoundSourceConfig } from '@/composables/useHostRoom';
import {
  type MusicProviderType,
  ScoringMode,
  type SpotifyPlaylistSummary,
} from '@/types/game';
import {
  MAX_SONGS_PER_ROUND,
  MAX_SUMMARY_DURATION_MS,
  MAX_TOTAL_ROUNDS,
  MIN_GAME_ROUNDS,
  MIN_SONGS_PER_ROUND,
  MIN_SUMMARY_DURATION_MS,
} from '@/utils/maskUtils';

defineProps<{
  authDisplayName: string | null;
  spotifyBannerSuccess: string | null;
  spotifyBannerError: string | null;
  errorMessage: string | null;
  spotifyConfigured: boolean | null;
  spotifyConnected: boolean | null;
  spotifyDrmAvailable: boolean | null;
  spotifyPlaylists: SpotifyPlaylistSummary[];
  loadingSpotifyPlaylists: boolean;
  disconnectingSpotify: boolean;
  busyAction: boolean;
  spotifySelectionMissing: boolean;
}>();

const emit = defineEmits<{
  (e: 'create-room'): void;
  (e: 'rejoin-room', code: string): void;
  (e: 'dismiss-spotify-success'): void;
  (e: 'dismiss-spotify-error'): void;
  (e: 'connect-spotify'): void;
  (e: 'disconnect-spotify'): void;
  (e: 'refresh-spotify-playlists'): void;
}>();

const hostDisplayName = defineModel<string>('hostDisplayName', { required: true });
const totalRoundsInput = defineModel<number>('totalRoundsInput', { required: true });
const songsPerRoundInput = defineModel<number>('songsPerRoundInput', { required: true });
const scoringModeInput = defineModel<ScoringMode>('scoringModeInput', { required: true });
const providerTypeInput = defineModel<MusicProviderType>('providerTypeInput', { required: true });
const selectedSpotifyPlaylistId = defineModel<string>('selectedSpotifyPlaylistId', {
  required: true,
});
const customizePerRound = defineModel<boolean>('customizePerRound', { required: true });
const perRoundOverrides = defineModel<Record<number, PerRoundSourceConfig>>('perRoundOverrides', {
  required: true,
});
const autoAdvanceEnabled = defineModel<boolean>('autoAdvanceEnabled', { required: true });
const summaryDelaySeconds = defineModel<number>('summaryDelaySeconds', { required: true });
const rejoinCodeInput = defineModel<string>('rejoinCodeInput', { required: true });
</script>

<template>
  <div class="row g-4 align-items-start">
    <div class="col-12 col-lg-7">
      <section class="ms-card p-4">
        <div class="d-flex justify-content-between align-items-center mb-3">
          <h1 class="h4 fw-bold mb-0">
            <i class="bi bi-plus-circle-fill text-warning me-2"></i>Create a Game Room
          </h1>
          <span class="badge text-bg-dark border border-secondary-subtle">
            Host: {{ authDisplayName || 'Host' }}
          </span>
        </div>

        <div
          v-if="spotifyBannerSuccess"
          class="alert alert-success py-2 small d-flex justify-content-between align-items-center gap-2"
        >
          <span><i class="bi bi-check-circle-fill me-2"></i>{{ spotifyBannerSuccess }}</span>
          <button
            type="button"
            class="btn-close btn-close-white btn-sm"
            aria-label="Dismiss Spotify notification"
            @click="emit('dismiss-spotify-success')"
          ></button>
        </div>

        <div
          v-if="spotifyBannerError"
          class="alert alert-warning py-2 small d-flex justify-content-between align-items-center gap-2"
        >
          <span>
            <i class="bi bi-exclamation-triangle-fill me-2"></i>{{ spotifyBannerError }}
          </span>
          <button
            type="button"
            class="btn-close btn-close-white btn-sm"
            aria-label="Dismiss Spotify error"
            @click="emit('dismiss-spotify-error')"
          ></button>
        </div>

        <div v-if="errorMessage" class="alert alert-danger py-2 small">
          <i class="bi bi-exclamation-triangle-fill me-2"></i>{{ errorMessage }}
        </div>

        <form class="d-flex flex-column gap-3" @submit.prevent="emit('create-room')">
          <div>
            <label for="hostDisplayNameInput" class="form-label small text-secondary fw-semibold">
              Host Display Name
            </label>
            <input
              id="hostDisplayNameInput"
              v-model="hostDisplayName"
              type="text"
              maxlength="40"
              required
              class="form-control bg-dark text-light border-secondary"
            />
          </div>

          <div class="row g-3">
            <div class="col-12 col-sm-6">
              <div class="d-flex justify-content-between align-items-center mb-1">
                <label
                  for="totalRoundsRange"
                  class="form-label small text-secondary fw-semibold mb-0"
                >
                  Game Rounds
                </label>
                <span class="badge text-bg-warning text-dark">{{ totalRoundsInput }} rounds</span>
              </div>
              <input
                id="totalRoundsRange"
                v-model.number="totalRoundsInput"
                type="range"
                :min="MIN_GAME_ROUNDS"
                :max="MAX_TOTAL_ROUNDS"
                step="1"
                class="form-range"
              />
              <div class="d-flex justify-content-between text-secondary small">
                <span>{{ MIN_GAME_ROUNDS }}</span>
                <span>{{ MAX_TOTAL_ROUNDS }}</span>
              </div>
            </div>

            <div class="col-12 col-sm-6">
              <div class="d-flex justify-content-between align-items-center mb-1">
                <label
                  for="songsPerRoundRange"
                  class="form-label small text-secondary fw-semibold mb-0"
                >
                  Songs per Round
                </label>
                <span class="badge text-bg-info text-dark">{{ songsPerRoundInput }} songs</span>
              </div>
              <input
                id="songsPerRoundRange"
                v-model.number="songsPerRoundInput"
                type="range"
                :min="MIN_SONGS_PER_ROUND"
                :max="MAX_SONGS_PER_ROUND"
                step="1"
                class="form-range"
              />
              <div class="d-flex justify-content-between text-secondary small">
                <span>{{ MIN_SONGS_PER_ROUND }}</span>
                <span>{{ MAX_SONGS_PER_ROUND }}</span>
              </div>
            </div>
          </div>

          <div>
            <label class="form-label small text-secondary fw-semibold">Scoring Rollup Mode</label>
            <div class="row g-2">
              <div class="col-12 col-sm-6">
                <button
                  type="button"
                  class="btn w-100 text-start p-2 px-3 border"
                  :class="
                    scoringModeInput === ScoringMode.Absolute
                      ? 'btn-outline-warning border-warning bg-warning bg-opacity-10 text-light'
                      : 'btn-outline-secondary text-light'
                  "
                  @click="scoringModeInput = ScoringMode.Absolute"
                >
                  <div class="fw-semibold small">Absolute Score</div>
                  <div class="text-secondary" style="font-size: 0.78rem">
                    Sum all Round points directly into Game total
                  </div>
                </button>
              </div>
              <div class="col-12 col-sm-6">
                <button
                  type="button"
                  class="btn w-100 text-start p-2 px-3 border"
                  :class="
                    scoringModeInput === ScoringMode.Relative
                      ? 'btn-outline-info border-info bg-info bg-opacity-10 text-light'
                      : 'btn-outline-secondary text-light'
                  "
                  @click="scoringModeInput = ScoringMode.Relative"
                >
                  <div class="fw-semibold small">Relative (1,000 pts / Round)</div>
                  <div class="text-secondary" style="font-size: 0.78rem">
                    Round winners earn 1,000 Game pts; others scale
                  </div>
                </button>
              </div>
            </div>
          </div>

          <HostSpotifySection
            v-model:provider-type-input="providerTypeInput"
            v-model:selected-spotify-playlist-id="selectedSpotifyPlaylistId"
            :spotify-configured="spotifyConfigured"
            :spotify-connected="spotifyConnected"
            :spotify-drm-available="spotifyDrmAvailable"
            :spotify-playlists="spotifyPlaylists"
            :loading-spotify-playlists="loadingSpotifyPlaylists"
            :disconnecting-spotify="disconnectingSpotify"
            :busy-action="busyAction"
            @connect-spotify="emit('connect-spotify')"
            @disconnect-spotify="emit('disconnect-spotify')"
            @refresh-spotify-playlists="emit('refresh-spotify-playlists')"
          />

          <HostPerRoundPlaylists
            v-model:customize-per-round="customizePerRound"
            v-model:per-round-overrides="perRoundOverrides"
            :total-rounds-count="totalRoundsInput"
            :songs-per-round-count="songsPerRoundInput"
            :default-provider="providerTypeInput"
            :default-playlist-id="selectedSpotifyPlaylistId"
            :spotify-connected="spotifyConnected"
            :spotify-playlists="spotifyPlaylists"
          />

          <div class="ms-subcard p-3">
            <div class="form-check form-switch">
              <input
                id="setupAutoAdvance"
                v-model="autoAdvanceEnabled"
                class="form-check-input"
                type="checkbox"
                role="switch"
              />
              <label class="form-check-label fw-semibold" for="setupAutoAdvance">
                Auto-advance after Summary
              </label>
            </div>
            <div class="small text-secondary mt-1">
              When disabled (default), you advance songs/rounds manually.
            </div>

            <div v-if="autoAdvanceEnabled" class="mt-3">
              <div class="d-flex justify-content-between small text-secondary mb-1">
                <span>Summary Delay</span>
                <span class="text-light fw-semibold">{{ summaryDelaySeconds }}s</span>
              </div>
              <input
                v-model.number="summaryDelaySeconds"
                type="range"
                :min="MIN_SUMMARY_DURATION_MS / 1000"
                :max="MAX_SUMMARY_DURATION_MS / 1000"
                step="1"
                class="form-range"
              />
            </div>
          </div>

          <button
            type="submit"
            class="btn btn-warning btn-lg fw-bold text-dark"
            :disabled="busyAction || spotifySelectionMissing"
          >
            <span v-if="busyAction" class="spinner-border spinner-border-sm me-2"></span>
            <i v-else class="bi bi-rocket-takeoff me-2"></i>Create Room
          </button>
        </form>
      </section>
    </div>

    <div class="col-12 col-lg-5">
      <section class="ms-card p-4">
        <h2 class="h5 fw-bold mb-2">
          <i class="bi bi-arrow-repeat text-info me-2"></i>Rejoin Existing Room
        </h2>
        <p class="text-secondary small mb-3">
          Lost your tab or refreshed? Enter your room code to recover host control using your
          authenticated account.
        </p>

        <form class="d-flex flex-column gap-2" @submit.prevent="emit('rejoin-room', rejoinCodeInput)">
          <input
            v-model="rejoinCodeInput"
            type="text"
            maxlength="12"
            placeholder="Room Code (e.g. ABCD)"
            class="form-control bg-dark text-light border-secondary ms-room-code text-uppercase"
          />
          <button
            type="submit"
            class="btn btn-outline-info fw-semibold"
            :disabled="busyAction || !rejoinCodeInput.trim()"
          >
            <i class="bi bi-box-arrow-in-right me-2"></i>Rejoin / Recover Host
          </button>
        </form>
      </section>
    </div>
  </div>
</template>
