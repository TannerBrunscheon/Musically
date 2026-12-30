<script setup lang="ts">
import { computed, onMounted, onServerPrefetch, ref, watch } from 'vue';
import { useRoute } from 'vue-router';
import HostActiveRoomConflictBanner from '@/components/host/setup/HostActiveRoomConflictBanner.vue';
import HostGameRulesPanel from '@/components/host/rules/HostGameRulesPanel.vue';
import MatchEventSettingsSection from '@/components/host/setup/MatchEventSettingsSection.vue';
import HostPerRoundPlaylists from '@/components/host/queue/HostPerRoundPlaylists.vue';
import HostSpotifySection from '@/components/host/setup/HostSpotifySection.vue';
import InfoTooltip from '@/components/shared/InfoTooltip.vue';
import type { ActiveHostConflict, CreateGameRoomPayload } from '@/composables/host/useHostGame';
import { useSpotifySetup } from '@/composables/useSpotifySetup';
import { leaguesApi } from '@/services/leaguesApi';
import { useAuthStore } from '@/stores/useAuthStore';
import { type LeagueDetailDto, LeagueMemberRole } from '@/types/leagues';
import {
  DEFAULT_MATCH_EVENT_SETTINGS,
  EndSongEarlyMode,
  type MatchEventSettingsDto,
  type MusicProviderType,
  type PerRoundSourceConfig,
  type RoomOptionsDto,
  type RoundConfigInputDto,
  ScoringMode,
} from '@/types/game';
import {
  createDefaultRoomOptions,
  detectGameRulesPreset,
  getGameRulesPresetLabel,
} from '@/utils/gameRulePresets';
import {
  clampGameRounds,
  clampSongsPerRound,
  clampSummaryDurationMs,
  DEFAULT_GAME_ROUNDS,
  DEFAULT_SONGS_PER_ROUND,
  DEFAULT_SUMMARY_DURATION_MS,
  MAX_SONGS_PER_ROUND,
  MAX_SUMMARY_DURATION_MS,
  MAX_GAME_ROUNDS,
  MIN_GAME_ROUNDS,
  MIN_SONGS_PER_ROUND,
  MIN_SUMMARY_DURATION_MS,
} from '@/utils/maskUtils';
import {
  DEFAULT_REVEAL_INTERVAL_MS,
  REVEAL_SPEED_PRESETS,
} from '@/utils/scoreboardReveal';

const props = defineProps<{
  authDisplayName: string | null;
  errorMessage: string | null;
  activeHostConflict?: ActiveHostConflict | null;
  busyAction: boolean;
}>();

const emit = defineEmits<{
  (e: 'create-room', payload: CreateGameRoomPayload): void;
  (e: 'rejoin-room', code: string): void;
  (e: 'open-conflict-room'): void;
  (e: 'replace-conflict-room'): void;
  (e: 'clear-conflict'): void;
  (e: 'clear-error'): void;
}>();

const route = useRoute();
const authStore = useAuthStore();

const hostDisplayName = ref(props.authDisplayName || 'Host');
const totalRoundsInput = ref(DEFAULT_GAME_ROUNDS);
const songsPerRoundInput = ref(DEFAULT_SONGS_PER_ROUND);
const activeSetupTab = ref<'setup' | 'rules'>('setup');
const matchSettingsModel = defineModel<MatchEventSettingsDto>('matchSettings', {
  default: () => ({ ...DEFAULT_MATCH_EVENT_SETTINGS }),
});
const gameRulesOptions = ref<RoomOptionsDto>(createDefaultRoomOptions());
const boundLeague = ref<LeagueDetailDto | null>(null);
const countsTowardStandings = ref(true);
const leagueBaselineRulesJson = ref<string | null>(null);
const savingLeagueDefault = ref(false);
const leagueDefaultNotice = ref<string | null>(null);

const isLeagueAdmin = computed(() => boundLeague.value?.currentUserRole === LeagueMemberRole.Admin);
const isLeagueRulesModified = computed(
  () => leagueBaselineRulesJson.value !== null && JSON.stringify(gameRulesOptions.value) !== leagueBaselineRulesJson.value,
);
const activePresetLabel = computed(() => {
  if (boundLeague.value) {
    return isLeagueRulesModified.value ? 'Modified' : 'League Default';
  }
  return getGameRulesPresetLabel(detectGameRulesPreset(gameRulesOptions.value));
});

async function loadBoundLeague(): Promise<void> {
  const slug = typeof route.query.league === 'string' ? route.query.league.trim() : '';
  if (!slug || typeof window === 'undefined') return;
  try {
    const loaded = await leaguesApi.getBySlug(slug);
    boundLeague.value = loaded;
    gameRulesOptions.value = { ...loaded.defaultRules };
    leagueBaselineRulesJson.value = JSON.stringify(gameRulesOptions.value);
    matchSettingsModel.value = {
      ...matchSettingsModel.value,
      competitionFormat: loaded.settings.competitionFormat,
      maxTeamSize: loaded.settings.maxTeamSize,
      allowTeamCreationInLobby: loaded.settings.allowWalkInTeams,
      requireRegisteredAccount: loaded.settings.requireRegisteredAccount,
    };
  } catch {
    boundLeague.value = null;
  }
}

async function saveAsLeagueDefault(): Promise<void> {
  if (!boundLeague.value || !isLeagueAdmin.value) return;
  savingLeagueDefault.value = true;
  leagueDefaultNotice.value = null;
  try {
    const updated = await leaguesApi.updateDefaultRules(boundLeague.value.slug, gameRulesOptions.value);
    boundLeague.value = updated;
    leagueBaselineRulesJson.value = JSON.stringify(gameRulesOptions.value);
    leagueDefaultNotice.value = 'Saved as League Default.';
    setTimeout(() => {
      if (leagueDefaultNotice.value === 'Saved as League Default.') {
        leagueDefaultNotice.value = null;
      }
    }, 3500);
  } catch (err) {
    leagueDefaultNotice.value = err instanceof Error ? err.message : 'Failed to save League Default.';
  } finally {
    savingLeagueDefault.value = false;
  }
}

onMounted(() => {
  void loadBoundLeague();
});
const scoringModeInput = computed<ScoringMode>({
  get: () => gameRulesOptions.value.scoring.scoringMode,
  set: (value) => {
    gameRulesOptions.value = {
      ...gameRulesOptions.value,
      scoring: { ...gameRulesOptions.value.scoring, scoringMode: value },
    };
  },
});
const providerTypeInput = ref<MusicProviderType>('local');
const customizePerRound = ref(false);
const perRoundOverrides = ref<Record<number, PerRoundSourceConfig>>({});
const autoAdvanceEnabled = ref(false);
const summaryDelaySeconds = ref(DEFAULT_SUMMARY_DURATION_MS / 1000);
const scoreboardRevealIntervalMs = ref(DEFAULT_REVEAL_INTERVAL_MS);
const endSongEarlyEnabled = computed(
  () => gameRulesOptions.value.pacing.endSongEarlyMode !== EndSongEarlyMode.Off,
);

function handleApplyPreset(nextOptions: RoomOptionsDto): void {
  autoAdvanceEnabled.value = nextOptions.autoAdvanceEnabled;
  summaryDelaySeconds.value = Math.round(clampSummaryDurationMs(nextOptions.summaryDurationMs) / 1000);
  scoreboardRevealIntervalMs.value = nextOptions.scoreboardRevealIntervalMs;
}
const rejoinCodeInput = ref('');
const validationError = ref<string | null>(null);

const spotify = useSpotifySetup(route, authStore, providerTypeInput, () => {
  validationError.value = null;
  emit('clear-error');
});

const spotifySelectionMissing = computed(
  () =>
    providerTypeInput.value === 'spotify' &&
    (!spotify.spotifyConnected.value || !spotify.selectedSpotifyPlaylistId.value),
);

const displayedError = computed(() => validationError.value ?? props.errorMessage);

watch(
  () => props.authDisplayName,
  (val) => {
    if (val && hostDisplayName.value === 'Host') {
      hostDisplayName.value = val;
    }
  },
);

spotify.syncSpotifyQueryBanners();

watch(
  () => [route.query.spotifyConnected, route.query.spotifyError],
  () => {
    spotify.syncSpotifyQueryBanners();
  },
);

onServerPrefetch(() => spotify.probeMusicProviders());

onMounted(() => {
  void spotify.probeMusicProviders();
});

function buildRoundConfigs(
  clampedRounds: number,
  clampedSongs: number,
): RoundConfigInputDto[] | null {
  if (!customizePerRound.value) {
    return null;
  }

  return Array.from({ length: clampedRounds }, (_, idx) => {
    const roundIdx = idx + 1;
    const override = perRoundOverrides.value[roundIdx];
    const pType = override?.providerType ?? providerTypeInput.value;
    const pId =
      pType === 'spotify'
        ? override?.externalPlaylistId || spotify.selectedSpotifyPlaylistId.value || null
        : null;
    const pName =
      pType === 'spotify'
        ? (spotify.spotifyPlaylists.value.find((pl) => pl.id === pId)?.name ?? null)
        : 'Built-in Demo Pack';
    return {
      roundNumber: roundIdx,
      providerType: pType,
      externalPlaylistId: pId,
      playlistName: pName,
      songsPerRound: clampSongsPerRound(override?.songsPerRound ?? clampedSongs),
      songDurationSecondsOverride: override?.songDurationSecondsOverride ?? null,
    };
  });
}

function handleCreateRoom(): void {
  if (!authStore.isAuthenticated) {
    authStore.login(route.fullPath || '/host');
    return;
  }

  if (providerTypeInput.value === 'spotify') {
    if (!spotify.spotifyConnected.value) {
      validationError.value =
        'Connect your Spotify Premium account before creating a Spotify room.';
      return;
    }
    if (!spotify.selectedSpotifyPlaylistId.value) {
      validationError.value = 'Select a Spotify playlist before creating a room.';
      return;
    }
  }

  validationError.value = null;
  emit('clear-error');

  const clampedRounds = clampGameRounds(totalRoundsInput.value);
  const clampedSongs = clampSongsPerRound(songsPerRoundInput.value);
  totalRoundsInput.value = clampedRounds;
  songsPerRoundInput.value = clampedSongs;

  const hostName = hostDisplayName.value.trim() || authStore.displayName || 'Host';
  const externalPlaylistId =
    providerTypeInput.value === 'spotify' ? spotify.selectedSpotifyPlaylistId.value : null;

  emit('create-room', {
    hostName,
    totalRounds: clampedRounds,
    songsPerRound: clampedSongs,
    scoringMode: scoringModeInput.value,
    providerType: providerTypeInput.value,
    externalPlaylistId,
    roundConfigs: buildRoundConfigs(clampedRounds, clampedSongs),
    autoAdvance: autoAdvanceEnabled.value,
    summaryDurationMs: clampSummaryDurationMs(summaryDelaySeconds.value * 1000),
    endSongEarlyEnabled: endSongEarlyEnabled.value,
    scoreboardRevealIntervalMs: scoreboardRevealIntervalMs.value,
    roomOptions: {
      ...gameRulesOptions.value,
      autoAdvanceEnabled: autoAdvanceEnabled.value,
      summaryDurationMs: clampSummaryDurationMs(summaryDelaySeconds.value * 1000),
      scoreboardRevealIntervalMs: scoreboardRevealIntervalMs.value,
    },
    matchSettings: { ...matchSettingsModel.value },
    leagueId: boundLeague.value?.leagueId ?? null,
    countsTowardStandings: boundLeague.value ? countsTowardStandings.value : true,
  });
}

defineExpose({
  providerTypeInput,
  spotifyConfigured: spotify.spotifyConfigured,
  spotifyConnected: spotify.spotifyConnected,
  spotifyPlaylists: spotify.spotifyPlaylists,
  selectedSpotifyPlaylistId: spotify.selectedSpotifyPlaylistId,
  handleConnectSpotify: spotify.handleConnectSpotify,
  handleDisconnectSpotify: spotify.handleDisconnectSpotify,
  handleCreateRoom,
  activeSetupTab,
  gameRulesOptions,
});
</script>

<template>
  <div class="d-flex flex-column gap-4">
    <section class="ms-card p-3 px-4 w-100">
      <div class="d-flex flex-wrap align-items-center justify-content-between gap-3">
        <div>
          <h2 class="h6 fw-bold mb-0">Rejoin Existing Room</h2>
          <p class="text-secondary small mb-0">
            Lost your tab or refreshed? Enter your room code to recover host control.
          </p>
        </div>

        <form
          class="d-flex align-items-center gap-2 flex-grow-1 flex-sm-grow-0"
          style="min-width: 18rem"
          @submit.prevent="emit('rejoin-room', rejoinCodeInput)"
        >
          <input
            v-model="rejoinCodeInput"
            type="text"
            maxlength="12"
            placeholder="Room Code (e.g. ABCD)"
            class="form-control form-control-sm bg-dark text-light border-secondary ms-room-code text-uppercase"
          />
          <button
            type="submit"
            class="btn btn-sm ms-btn-ghost fw-semibold text-nowrap"
            :disabled="busyAction || !rejoinCodeInput.trim()"
          >
            Rejoin / Recover
          </button>
        </form>
      </div>
    </section>

    <section class="ms-card p-4 w-100">
        <div class="d-flex justify-content-between align-items-baseline mb-3">
          <h1 class="h4 fw-bold mb-0">Create a Game Room</h1>
        </div>

        <div
          v-if="boundLeague"
          class="ms-subcard border-warning p-3 mb-3 d-flex flex-wrap align-items-center justify-content-between gap-2"
          data-testid="league-match-banner"
        >
          <div>
            <div class="small text-warning fw-bold text-uppercase">League Match</div>
            <div class="fw-semibold text-light">{{ boundLeague.name }}</div>
          </div>
          <div class="d-flex flex-wrap align-items-center gap-3">
            <div class="form-check form-switch mb-0">
              <input
                id="league-counts-toward-standings"
                v-model="countsTowardStandings"
                class="form-check-input"
                type="checkbox"
              />
              <label class="form-check-label small fw-semibold text-light" for="league-counts-toward-standings">
                Counts Toward Standings
                <InfoTooltip text="Uncheck for an Exhibition / Fun Night (scores won't affect League Standings; attendance still counts toward Regular if enabled)." />
              </label>
            </div>
            <button
              v-if="isLeagueAdmin && isLeagueRulesModified"
              type="button"
              class="btn btn-outline-warning btn-sm fw-semibold"
              :disabled="savingLeagueDefault"
              @click="saveAsLeagueDefault"
            >
              {{ savingLeagueDefault ? 'Saving…' : 'Save as League Default' }}
            </button>
          </div>
          <div v-if="leagueDefaultNotice" class="w-100 small text-warning">{{ leagueDefaultNotice }}</div>
        </div>

        <div v-if="spotify.spotifyBannerSuccess.value" class="alert alert-success py-2 small d-flex justify-content-between align-items-center gap-2">
          <span><i class="bi bi-check-circle-fill me-2"></i>{{ spotify.spotifyBannerSuccess.value }}</span>
          <button type="button" class="btn-close btn-close-white btn-sm" aria-label="Dismiss Spotify notification" @click="spotify.spotifyBannerSuccess.value = null"></button>
        </div>

        <div v-if="spotify.spotifyBannerError.value" class="alert alert-warning py-2 small d-flex justify-content-between align-items-center gap-2">
          <span><i class="bi bi-exclamation-triangle-fill me-2"></i>{{ spotify.spotifyBannerError.value }}</span>
          <button type="button" class="btn-close btn-close-white btn-sm" aria-label="Dismiss Spotify error" @click="spotify.spotifyBannerError.value = null"></button>
        </div>

        <HostActiveRoomConflictBanner
          v-if="activeHostConflict"
          :conflict="activeHostConflict"
          :busy-action="busyAction"
          @open-room="emit('open-conflict-room')"
          @replace-room="emit('replace-conflict-room')"
          @dismiss="emit('clear-conflict')"
        />

        <div v-if="displayedError" class="alert alert-danger py-2 small">
          <i class="bi bi-exclamation-triangle-fill me-2"></i>{{ displayedError }}
        </div>

        <div class="ms-tab-bar mb-3" role="tablist" aria-label="Game Setup Sections">
          <button
            type="button"
            role="tab"
            class="ms-tab-btn"
            :class="{ 'ms-tab-btn--active': activeSetupTab === 'setup' }"
            :aria-selected="activeSetupTab === 'setup'"
            @click="activeSetupTab = 'setup'"
          >
            Room Setup
          </button>
          <button
            type="button"
            role="tab"
            class="ms-tab-btn"
            :class="{ 'ms-tab-btn--active': activeSetupTab === 'rules' }"
            :aria-selected="activeSetupTab === 'rules'"
            @click="activeSetupTab = 'rules'"
          >
            <i class="bi bi-sliders2-vertical me-1"></i>Game Rules
            <span class="badge bg-dark border border-secondary text-warning ms-1">
              {{ activePresetLabel }}
            </span>
          </button>
        </div>

        <HostGameRulesPanel
          v-if="activeSetupTab === 'rules'"
          v-model="gameRulesOptions"
          :busy="busyAction"
          @apply-preset="handleApplyPreset"
        />

        <form v-else class="d-flex flex-column gap-3" @submit.prevent="handleCreateRoom">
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
                  class="form-label small text-light fw-semibold mb-0"
                >
                  Game Rounds
                </label>
                <span class="small fw-semibold text-light font-monospace">{{ totalRoundsInput }}</span>
              </div>
              <input
                id="totalRoundsRange"
                v-model.number="totalRoundsInput"
                type="range"
                :min="MIN_GAME_ROUNDS"
                :max="MAX_GAME_ROUNDS"
                step="1"
                class="form-range"
              />
            </div>

            <div class="col-12 col-sm-6">
              <div class="d-flex justify-content-between align-items-center mb-1">
                <label
                  for="songsPerRoundRange"
                  class="form-label small text-secondary fw-semibold mb-0"
                >
                  Songs per Round
                </label>
                <span class="small fw-semibold text-light font-monospace">{{ songsPerRoundInput }}</span>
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
            </div>
          </div>

          <MatchEventSettingsSection
            v-model="matchSettingsModel"
            :disabled="busyAction"
            id-prefix="setupMatch"
          />

          <div>
            <div id="scoring-rollup-label" class="form-label small text-light fw-semibold">
              Scoring Rollup Mode
            </div>
            <div class="row g-2" role="group" aria-labelledby="scoring-rollup-label">
              <div class="col-12 col-sm-6">
                <button
                  type="button"
                  class="ms-choice-card"
                  :class="{ 'ms-choice-card--active': scoringModeInput === ScoringMode.Absolute }"
                  :aria-pressed="scoringModeInput === ScoringMode.Absolute"
                  @click="scoringModeInput = ScoringMode.Absolute"
                >
                  <div class="fw-semibold small">Absolute Score</div>
                  <div class="text-secondary mt-1" style="font-size: 0.78rem">
                    Sum all Round points directly into Game total
                  </div>
                </button>
              </div>
              <div class="col-12 col-sm-6">
                <button
                  type="button"
                  class="ms-choice-card"
                  :class="{ 'ms-choice-card--active-info': scoringModeInput === ScoringMode.Relative }"
                  :aria-pressed="scoringModeInput === ScoringMode.Relative"
                  @click="scoringModeInput = ScoringMode.Relative"
                >
                  <div class="fw-semibold small">Relative (1,000 pts / Round)</div>
                  <div class="text-secondary mt-1" style="font-size: 0.78rem">
                    Round winners earn 1,000 Game pts; others scale
                  </div>
                </button>
              </div>
            </div>
          </div>

          <HostSpotifySection
            v-model:provider-type-input="providerTypeInput"
            v-model:selected-spotify-playlist-id="spotify.selectedSpotifyPlaylistId.value"
            :spotify-configured="spotify.spotifyConfigured.value"
            :spotify-connected="spotify.spotifyConnected.value"
            :spotify-drm-available="spotify.spotifyDrmAvailable.value"
            :spotify-playlists="spotify.spotifyPlaylists.value"
            :loading-spotify-playlists="spotify.loadingSpotifyPlaylists.value"
            :disconnecting-spotify="spotify.disconnectingSpotify.value"
            :busy-action="busyAction"
            @connect-spotify="spotify.handleConnectSpotify"
            @disconnect-spotify="spotify.handleDisconnectSpotify"
            @refresh-spotify-playlists="spotify.fetchSpotifyPlaylists"
          />

          <HostPerRoundPlaylists
            v-model:customize-per-round="customizePerRound"
            v-model:per-round-overrides="perRoundOverrides"
            :total-rounds-count="totalRoundsInput"
            :songs-per-round-count="songsPerRoundInput"
            :default-provider="providerTypeInput"
            :default-playlist-id="spotify.selectedSpotifyPlaylistId.value"
            :default-song-duration-seconds="gameRulesOptions.pacing.songDurationSeconds"
            :spotify-configured="spotify.spotifyConfigured.value"
            :spotify-connected="spotify.spotifyConnected.value"
            :spotify-playlists="spotify.spotifyPlaylists.value"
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

            <div class="border-top border-secondary-subtle mt-3 pt-3 d-flex flex-column gap-3">
              <div>
                <label
                  for="setupRevealSpeedSelect"
                  class="form-label small text-secondary fw-semibold mb-1"
                >
                  Stage Leaderboard Reveal Speed
                </label>
                <select
                  id="setupRevealSpeedSelect"
                  v-model.number="scoreboardRevealIntervalMs"
                  class="form-select form-select-sm bg-dark text-light border-secondary"
                >
                  <option
                    v-for="preset in REVEAL_SPEED_PRESETS"
                    :key="preset.intervalMs"
                    :value="preset.intervalMs"
                  >
                    {{ preset.label }} &mdash; {{ preset.description }}
                  </option>
                </select>
              </div>
            </div>
          </div>

          <button
            type="submit"
            class="btn btn-warning btn-lg fw-bold text-dark"
            :disabled="busyAction || spotifySelectionMissing"
          >
            <span v-if="busyAction" class="spinner-border spinner-border-sm me-2"></span>
            Create Room
          </button>
        </form>
      </section>
  </div>
</template>
