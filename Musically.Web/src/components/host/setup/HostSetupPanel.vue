<script setup lang="ts">
import { AlertTriangle, CheckCircle2, SlidersVertical, X } from '@lucide/vue';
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
import { handleTablistKeydown } from '@/utils/tablistKeys';

const SETUP_TABS = ['setup', 'rules'] as const;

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

function handleSetupTabKeydown(event: KeyboardEvent): void {
  handleTablistKeydown(event, SETUP_TABS, activeSetupTab.value, (next) => {
    activeSetupTab.value = next;
  });
}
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

const spotifySelectionMissing = computed(() => {
  if (providerTypeInput.value !== 'spotify') {
    return false;
  }
  if (!spotify.spotifyConnected.value || spotify.spotifyPlaylists.value.length === 0) {
    return true;
  }
  const validIds = new Set(spotify.spotifyPlaylists.value.map((pl) => pl.id));
  for (let rIdx = 1; rIdx <= totalRoundsInput.value; rIdx += 1) {
    const pid = perRoundOverrides.value[rIdx]?.externalPlaylistId;
    if (!pid || !validIds.has(pid)) {
      return true;
    }
  }
  return false;
});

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
): RoundConfigInputDto[] {
  const provider = providerTypeInput.value;
  return Array.from({ length: clampedRounds }, (_, idx) => {
    const roundIdx = idx + 1;
    const override = perRoundOverrides.value[roundIdx];
    const pId = provider === 'spotify' ? override?.externalPlaylistId || null : null;
    const pName =
      provider === 'spotify'
        ? (spotify.spotifyPlaylists.value.find((pl) => pl.id === pId)?.name ?? null)
        : 'Built-in Demo Pack';
    return {
      roundNumber: roundIdx,
      providerType: provider,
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

  const clampedRounds = clampGameRounds(totalRoundsInput.value);
  const clampedSongs = clampSongsPerRound(songsPerRoundInput.value);
  totalRoundsInput.value = clampedRounds;
  songsPerRoundInput.value = clampedSongs;

  const roundConfigs = buildRoundConfigs(clampedRounds, clampedSongs);
  if (providerTypeInput.value === 'spotify') {
    if (!spotify.spotifyConnected.value) {
      validationError.value =
        'Connect your Spotify Premium account before creating a Spotify room.';
      return;
    }
    if (roundConfigs.some((rc) => !rc.externalPlaylistId)) {
      validationError.value =
        'Select a Spotify playlist for every round before creating a room.';
      return;
    }
  }

  validationError.value = null;
  emit('clear-error');

  const hostName = hostDisplayName.value.trim() || authStore.displayName || 'Host';
  const externalPlaylistId =
    providerTypeInput.value === 'spotify' ? (roundConfigs[0]?.externalPlaylistId ?? null) : null;

  emit('create-room', {
    hostName,
    totalRounds: clampedRounds,
    songsPerRound: clampedSongs,
    scoringMode: scoringModeInput.value,
    providerType: providerTypeInput.value,
    externalPlaylistId,
    roundConfigs,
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
  perRoundOverrides,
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
  <div class="flex flex-col gap-4">
    <section class="ms-card p-3.5 px-4 w-full">
      <div class="flex flex-wrap items-center justify-between gap-3">
        <div>
          <h2 class="text-sm font-bold mb-0">Rejoin Existing Room</h2>
          <p class="text-ink-muted text-xs mb-0">
            Lost your tab or refreshed? Enter your room code to recover host control.
          </p>
        </div>

        <form
          class="flex items-center gap-2 flex-1 sm:flex-initial min-w-[18rem]"
          @submit.prevent="emit('rejoin-room', rejoinCodeInput)"
        >
          <input
            v-model="rejoinCodeInput"
            type="text"
            maxlength="12"
            placeholder="Room Code (e.g. ABCD)"
            class="ms-input ms-input-sm ms-room-code uppercase"
          />
          <button
            type="submit"
            class="ms-btn ms-btn-sm ms-btn-ghost shrink-0"
            :disabled="busyAction || !rejoinCodeInput.trim()"
          >
            Rejoin / Recover
          </button>
        </form>
      </div>
    </section>

    <section class="ms-card p-4 w-full">
      <div class="flex justify-between items-baseline mb-3">
        <h1 class="text-xl font-bold mb-0">Create a Game Room</h1>
      </div>

      <div
        v-if="boundLeague"
        class="ms-subcard border-accent p-3 mb-3 flex flex-wrap items-center justify-between gap-2"
        data-testid="league-match-banner"
      >
        <div>
          <div class="text-xs text-accent font-bold uppercase">League Match</div>
          <div class="font-semibold text-ink">{{ boundLeague.name }}</div>
        </div>
        <div class="flex flex-wrap items-center gap-3">
          <div class="inline-flex items-center gap-1">
            <label class="inline-flex items-center gap-2 text-xs font-semibold text-ink cursor-pointer" for="league-counts-toward-standings">
              <input
                id="league-counts-toward-standings"
                v-model="countsTowardStandings"
                class="ms-checkbox"
                type="checkbox"
              />
              <span>Counts Toward Standings</span>
            </label>
            <InfoTooltip label="Counts Toward Standings" text="Uncheck for an Exhibition / Fun Night (scores won't affect League Standings; attendance still counts toward Regular if enabled)." />
          </div>
          <button
            v-if="isLeagueAdmin && isLeagueRulesModified"
            type="button"
            class="ms-btn ms-btn-sm ms-btn-outline-accent"
            :disabled="savingLeagueDefault"
            @click="saveAsLeagueDefault"
          >
            {{ savingLeagueDefault ? 'Saving…' : 'Save as League Default' }}
          </button>
        </div>
        <div v-if="leagueDefaultNotice" class="w-full text-xs text-accent">{{ leagueDefaultNotice }}</div>
      </div>

      <div v-if="spotify.spotifyBannerSuccess.value" class="ms-alert ms-alert-success py-2 text-xs mb-3 flex justify-between items-center gap-2">
        <span class="inline-flex items-center gap-2">
          <CheckCircle2 :size="15" class="shrink-0" aria-hidden="true" />
          <span>{{ spotify.spotifyBannerSuccess.value }}</span>
        </span>
        <button type="button" class="ms-btn ms-btn-sm ms-btn-ghost p-1" aria-label="Dismiss Spotify notification" @click="spotify.spotifyBannerSuccess.value = null">
          <X :size="14" aria-hidden="true" />
        </button>
      </div>

      <div v-if="spotify.spotifyBannerError.value" class="ms-alert ms-alert-warning py-2 text-xs mb-3 flex justify-between items-center gap-2">
        <span class="inline-flex items-center gap-2">
          <AlertTriangle :size="15" class="shrink-0" aria-hidden="true" />
          <span>{{ spotify.spotifyBannerError.value }}</span>
        </span>
        <button type="button" class="ms-btn ms-btn-sm ms-btn-ghost p-1" aria-label="Dismiss Spotify error" @click="spotify.spotifyBannerError.value = null">
          <X :size="14" aria-hidden="true" />
        </button>
      </div>

      <HostActiveRoomConflictBanner
        v-if="activeHostConflict"
        :conflict="activeHostConflict"
        :busy-action="busyAction"
        @open-room="emit('open-conflict-room')"
        @replace-room="emit('replace-conflict-room')"
        @dismiss="emit('clear-conflict')"
      />

      <div v-if="displayedError" class="ms-alert ms-alert-danger py-2 text-xs mb-3 flex items-center gap-2">
        <AlertTriangle :size="15" class="shrink-0" aria-hidden="true" />
        <span>{{ displayedError }}</span>
      </div>

      <div
        class="ms-tab-bar ms-tabs-scroll mb-3"
        role="tablist"
        aria-label="Game Setup Sections"
        @keydown="handleSetupTabKeydown"
      >
        <button
          type="button"
          role="tab"
          class="ms-tab-btn shrink-0"
          :class="{ 'ms-tab-btn--active': activeSetupTab === 'setup' }"
          :aria-selected="activeSetupTab === 'setup'"
          :tabindex="activeSetupTab === 'setup' ? 0 : -1"
          @click="activeSetupTab = 'setup'"
        >
          Room Setup
        </button>
        <button
          type="button"
          role="tab"
          class="ms-tab-btn shrink-0 inline-flex items-center gap-1.5"
          :class="{ 'ms-tab-btn--active': activeSetupTab === 'rules' }"
          :aria-selected="activeSetupTab === 'rules'"
          :tabindex="activeSetupTab === 'rules' ? 0 : -1"
          @click="activeSetupTab = 'rules'"
        >
          <SlidersVertical :size="14" aria-hidden="true" />
          <span>Game Rules</span>
          <span class="ms-badge bg-canvas border border-white/15 text-accent ml-1">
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

      <form v-else class="flex flex-col gap-3" @submit.prevent="handleCreateRoom">
        <div>
          <label for="hostDisplayNameInput" class="block text-xs text-ink-muted font-semibold mb-1">
            Host Display Name
          </label>
          <input
            id="hostDisplayNameInput"
            v-model="hostDisplayName"
            type="text"
            maxlength="40"
            required
            class="ms-input"
          />
        </div>

        <div class="grid grid-cols-1 sm:grid-cols-2 gap-3">
          <div>
            <div class="flex justify-between items-center mb-1">
              <label
                for="totalRoundsRange"
                class="text-xs text-ink font-semibold mb-0"
              >
                Game Rounds
              </label>
              <span class="text-xs font-semibold text-ink font-mono">{{ totalRoundsInput }}</span>
            </div>
            <input
              id="totalRoundsRange"
              v-model.number="totalRoundsInput"
              type="range"
              :min="MIN_GAME_ROUNDS"
              :max="MAX_GAME_ROUNDS"
              step="1"
              class="w-full accent-accent"
            />
          </div>

          <div>
            <div class="flex justify-between items-center mb-1">
              <label
                for="songsPerRoundRange"
                class="text-xs text-ink-muted font-semibold mb-0"
              >
                Songs per Round
              </label>
              <span class="text-xs font-semibold text-ink font-mono">{{ songsPerRoundInput }}</span>
            </div>
            <input
              id="songsPerRoundRange"
              v-model.number="songsPerRoundInput"
              type="range"
              :min="MIN_SONGS_PER_ROUND"
              :max="MAX_SONGS_PER_ROUND"
              step="1"
              class="w-full accent-accent"
            />
          </div>
        </div>

        <HostSpotifySection
          v-model:provider-type-input="providerTypeInput"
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
          v-model:per-round-overrides="perRoundOverrides"
          :provider-type="providerTypeInput"
          :total-rounds-count="totalRoundsInput"
          :songs-per-round-count="songsPerRoundInput"
          :default-song-duration-seconds="gameRulesOptions.pacing.songDurationSeconds"
          :spotify-configured="spotify.spotifyConfigured.value"
          :spotify-connected="spotify.spotifyConnected.value"
          :spotify-playlists="spotify.spotifyPlaylists.value"
        />

        <MatchEventSettingsSection
          v-model="matchSettingsModel"
          :disabled="busyAction"
          id-prefix="setupMatch"
        />

        <div>
          <div id="scoring-rollup-label" class="text-xs text-ink font-semibold mb-1.5">
            Scoring Rollup Mode
          </div>
          <div class="grid grid-cols-1 sm:grid-cols-2 gap-2" role="group" aria-labelledby="scoring-rollup-label">
            <button
              type="button"
              class="ms-choice-card"
              :class="{ 'ms-choice-card--active': scoringModeInput === ScoringMode.Absolute }"
              :aria-pressed="scoringModeInput === ScoringMode.Absolute"
              @click="scoringModeInput = ScoringMode.Absolute"
            >
              <div class="font-semibold text-xs">Absolute Score</div>
              <div class="text-ink-muted mt-1 text-[0.78rem]">
                Sum all Round points directly into Game total
              </div>
            </button>
            <button
              type="button"
              class="ms-choice-card"
              :class="{ 'ms-choice-card--active-info': scoringModeInput === ScoringMode.Relative }"
              :aria-pressed="scoringModeInput === ScoringMode.Relative"
              @click="scoringModeInput = ScoringMode.Relative"
            >
              <div class="font-semibold text-xs">Relative (1,000 pts / Round)</div>
              <div class="text-ink-muted mt-1 text-[0.78rem]">
                Round winners earn 1,000 Game pts; others scale
              </div>
            </button>
          </div>
        </div>

        <div class="ms-subcard p-3">
          <label class="inline-flex items-center gap-2 font-semibold text-sm cursor-pointer" for="setupAutoAdvance">
            <input
              id="setupAutoAdvance"
              v-model="autoAdvanceEnabled"
              class="ms-switch"
              type="checkbox"
              switch
              role="switch"
            />
            <span>Auto-advance after Summary</span>
          </label>
          <div class="text-xs text-ink-muted mt-1">
            When disabled (default), you advance songs/rounds manually.
          </div>

          <div v-if="autoAdvanceEnabled" class="mt-3">
            <div class="flex justify-between text-xs text-ink-muted mb-1">
              <span>Summary Delay</span>
              <span class="text-ink font-semibold">{{ summaryDelaySeconds }}s</span>
            </div>
            <input
              v-model.number="summaryDelaySeconds"
              type="range"
              :min="MIN_SUMMARY_DURATION_MS / 1000"
              :max="MAX_SUMMARY_DURATION_MS / 1000"
              step="1"
              class="w-full accent-accent"
            />
          </div>

          <div class="border-t border-white/10 mt-3 pt-3 flex flex-col gap-3">
            <div>
              <label
                for="setupRevealSpeedSelect"
                class="block text-xs text-ink-muted font-semibold mb-1"
              >
                Stage Leaderboard Reveal Speed
              </label>
              <select
                id="setupRevealSpeedSelect"
                v-model.number="scoreboardRevealIntervalMs"
                class="ms-select ms-select-sm"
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
          class="ms-btn ms-btn-lg ms-btn-accent"
          :disabled="busyAction || spotifySelectionMissing"
        >
          <span v-if="busyAction" class="ms-spinner w-4 h-4"></span>
          <span>Create Room</span>
        </button>
      </form>
    </section>
  </div>
</template>
