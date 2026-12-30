<script setup lang="ts">
import { computed, onMounted, ref } from 'vue';
import { leaguesApi } from '@/services/leaguesApi';
import { seasonsApi } from '@/services/seasonsApi';
import type { LeagueDetailDto, LeagueRecentMatchDto, LeagueSettingsDto } from '@/types/leagues';
import {
  DEFAULT_SEASON_RULES,
  type SeasonOverviewDto,
  SeasonRosterCarryOver,
  type SeasonRulesDto,
  SeasonScoringMode,
  SeasonStatus,
  SeasonTiebreaker,
} from '@/types/seasons';

const props = defineProps<{
  league: LeagueDetailDto;
  draftSettings: LeagueSettingsDto;
}>();

const emit = defineEmits<{
  'update:league': [value: LeagueDetailDto];
  'update:seasonsEnabled': [value: boolean];
}>();

const overview = ref<SeasonOverviewDto | null>(null);
const recentMatches = ref<LeagueRecentMatchDto[]>([]);
const defaultRules = ref<SeasonRulesDto>({ ...DEFAULT_SEASON_RULES });
const placementText = ref(DEFAULT_SEASON_RULES.placementPoints.join(', '));
const newSeasonName = ref('');
const newTargetWeeks = ref<number | undefined>(undefined);
const backfillExisting = ref(false);
const voidReasonByRoom = ref<Record<string, string>>({});
const loading = ref(true);
const busy = ref(false);
const error = ref('');
const statusMessage = ref('');

const openSeason = computed(() => overview.value?.openSeason ?? null);
const hasAnySeasons = computed(() => (overview.value?.seasons.length ?? 0) > 0);
const seasonsEnabled = computed(() => Boolean(props.draftSettings.seasonsEnabled));

const tiebreakerLabels: Record<SeasonTiebreaker, string> = {
  [SeasonTiebreaker.MatchWins]: 'Match Wins',
  [SeasonTiebreaker.HighestSingleMatchScore]: 'Highest Single Match',
  [SeasonTiebreaker.AverageScore]: 'Average Score',
};

function parsePlacementPoints(raw: string): number[] {
  const nums = raw
    .split(',')
    .map((s) => Number.parseInt(s.trim(), 10))
    .filter((n) => Number.isFinite(n) && n >= 0);
  return nums.length > 0 ? nums : [...DEFAULT_SEASON_RULES.placementPoints];
}

async function load() {
  loading.value = true;
  error.value = '';
  try {
    const [ov, matches] = await Promise.all([
      seasonsApi.getOverview(props.league.slug),
      leaguesApi.listRecentMatches(props.league.slug),
    ]);
    overview.value = ov;
    recentMatches.value = matches;
    defaultRules.value = {
      ...ov.defaultSeasonRules,
      placementPoints: [...(ov.defaultSeasonRules.placementPoints ?? DEFAULT_SEASON_RULES.placementPoints)],
      tiebreakers: [...(ov.defaultSeasonRules.tiebreakers ?? DEFAULT_SEASON_RULES.tiebreakers)],
    };
    placementText.value = defaultRules.value.placementPoints.join(', ');
  } catch (err) {
    error.value = err instanceof Error ? err.message : 'Unable to load seasons.';
  } finally {
    loading.value = false;
  }
}

async function toggleSeasonsEnabled(enabled: boolean) {
  busy.value = true;
  error.value = '';
  statusMessage.value = '';
  try {
    const nextSettings: LeagueSettingsDto = { ...props.league.settings, seasonsEnabled: enabled };
    const updated = await leaguesApi.updateSettings(props.league.slug, props.league.name, nextSettings);
    emit('update:league', updated);
    emit('update:seasonsEnabled', enabled);
    statusMessage.value = enabled
      ? 'Seasons enabled for this League.'
      : 'Seasons hidden. Past archived seasons and trophies remain safely preserved.';
    await load();
  } catch (err) {
    error.value = err instanceof Error ? err.message : 'Failed to update Seasons toggle.';
  } finally {
    busy.value = false;
  }
}

async function saveDefaultRules() {
  busy.value = true;
  error.value = '';
  statusMessage.value = '';
  try {
    const payload: SeasonRulesDto = {
      ...defaultRules.value,
      placementPoints: parsePlacementPoints(placementText.value),
    };
    await seasonsApi.updateDefaultRules(props.league.slug, payload);
    statusMessage.value = 'Default Season Rules saved.';
    await load();
  } catch (err) {
    error.value = err instanceof Error ? err.message : 'Failed to save default Season Rules.';
  } finally {
    busy.value = false;
  }
}

function moveTiebreaker(index: number, delta: number) {
  const target = index + delta;
  if (target < 0 || target >= defaultRules.value.tiebreakers.length) return;
  const copy = [...defaultRules.value.tiebreakers];
  const [item] = copy.splice(index, 1);
  if (item === undefined) return;
  copy.splice(target, 0, item);
  defaultRules.value.tiebreakers = copy;
}

async function startNewSeason() {
  busy.value = true;
  error.value = '';
  statusMessage.value = '';
  try {
    const rules: SeasonRulesDto = {
      ...defaultRules.value,
      placementPoints: parsePlacementPoints(placementText.value),
    };
    await seasonsApi.createSeason(props.league.slug, {
      name: newSeasonName.value.trim() || undefined,
      rules,
      targetWeeks: newTargetWeeks.value || null,
      backfillExistingMatches: !hasAnySeasons.value && backfillExisting.value,
    });
    newSeasonName.value = '';
    newTargetWeeks.value = undefined;
    backfillExisting.value = false;
    statusMessage.value = 'New season created.';
    await load();
  } catch (err) {
    error.value = err instanceof Error ? err.message : 'Could not start season.';
  } finally {
    busy.value = false;
  }
}

async function activateSeason() {
  if (!openSeason.value) return;
  busy.value = true;
  error.value = '';
  statusMessage.value = '';
  try {
    await seasonsApi.activateSeason(props.league.slug, openSeason.value.season.seasonId);
    statusMessage.value = 'Season activated.';
    await load();
  } catch (err) {
    error.value = err instanceof Error ? err.message : 'Could not activate season.';
  } finally {
    busy.value = false;
  }
}

async function archiveSeason() {
  if (!openSeason.value) return;
  busy.value = true;
  error.value = '';
  statusMessage.value = '';
  try {
    const archived = await seasonsApi.archiveSeason(props.league.slug, openSeason.value.season.seasonId);
    statusMessage.value =
      archived.champions.length > 0
        ? `Archived ${archived.name}. Champion: ${archived.champions.map((c) => c.entityName).join(', ')}.`
        : `Archived ${archived.name} (no counted matches played).`;
    await load();
  } catch (err) {
    error.value = err instanceof Error ? err.message : 'Could not archive season.';
  } finally {
    busy.value = false;
  }
}

async function voidMatch(roomCode: string) {
  busy.value = true;
  error.value = '';
  statusMessage.value = '';
  try {
    await seasonsApi.voidMatch(props.league.slug, roomCode, voidReasonByRoom.value[roomCode]);
    statusMessage.value = `Match ${roomCode} voided and excluded from standings.`;
    await load();
  } catch (err) {
    error.value = err instanceof Error ? err.message : 'Could not void match.';
  } finally {
    busy.value = false;
  }
}

async function restoreMatch(roomCode: string) {
  busy.value = true;
  error.value = '';
  statusMessage.value = '';
  try {
    await seasonsApi.restoreMatch(props.league.slug, roomCode);
    statusMessage.value = `Match ${roomCode} restored.`;
    await load();
  } catch (err) {
    error.value = err instanceof Error ? err.message : 'Could not restore match.';
  } finally {
    busy.value = false;
  }
}

onMounted(load);
</script>

<template>
  <div class="flex flex-col gap-4">
    <div v-if="error" class="ms-alert ms-alert-danger py-2 text-xs mb-0">{{ error }}</div>
    <div v-if="statusMessage" class="ms-alert ms-alert-success py-2 text-xs mb-0">{{ statusMessage }}</div>

    <!-- Opt-in Toggle -->
    <div class="ms-card p-3.5 md:p-4 text-ink">
      <div class="flex flex-wrap items-center justify-between gap-3">
        <div>
          <h2 class="text-lg font-bold mb-1">Seasons</h2>
          <p class="text-xs text-ink-muted mb-0">
            Enable Seasons to run resettable seasonal leaderboards, placement points, drop-lowest-week rules, frozen rosters, and Champion trophies.
          </p>
        </div>
        <label class="inline-flex items-center gap-2 cursor-pointer text-sm font-semibold text-ink" for="seasons-enabled-toggle">
          <input
            id="seasons-enabled-toggle"
            class="ms-switch"
            type="checkbox"
            switch
            role="switch"
            :checked="seasonsEnabled"
            :disabled="busy || loading"
            @change="toggleSeasonsEnabled(($event.target as HTMLInputElement).checked)"
          />
          <span>{{ seasonsEnabled ? 'Enabled' : 'Disabled' }}</span>
        </label>
      </div>
    </div>

    <div v-if="loading" class="text-ink-muted">Loading season data…</div>

    <template v-else-if="seasonsEnabled">
      <!-- Current Season Control Card -->
      <div class="ms-card p-3.5 md:p-4 text-ink">
        <div class="flex flex-wrap items-center justify-between gap-2 mb-3">
          <h2 class="text-lg font-bold mb-0">Current Season</h2>
          <span v-if="openSeason" class="ms-badge" :class="openSeason.season.status === SeasonStatus.Active ? 'ms-badge-success' : 'ms-badge-info'">
            {{ openSeason.season.status === SeasonStatus.Active ? 'Active' : 'Registration Open' }}
          </span>
        </div>

        <template v-if="openSeason">
          <div class="flex flex-wrap justify-between items-center gap-3 mb-3">
            <div>
              <div class="text-lg font-semibold text-accent">
                Season {{ openSeason.season.seasonNumber }} — {{ openSeason.season.name }}
              </div>
              <div class="text-xs text-ink-muted">
                {{ openSeason.season.countedMatches }} counted match{{ openSeason.season.countedMatches === 1 ? '' : 'es' }} ·
                {{ openSeason.season.rosterCount }} on roster ·
                Rules:
                <span class="font-semibold" :class="openSeason.season.rulesLocked ? 'text-accent' : 'text-info'">
                  {{ openSeason.season.rulesLocked ? 'Locked' : 'Editable until Week 1 completes' }}
                </span>
              </div>
            </div>
            <div class="flex gap-2">
              <button
                v-if="openSeason.season.status === SeasonStatus.RegistrationOpen"
                type="button"
                class="ms-btn ms-btn-sm ms-btn-outline-info"
                :disabled="busy"
                @click="activateSeason"
              >
                Activate Season
              </button>
              <button
                type="button"
                class="ms-btn ms-btn-sm ms-btn-accent"
                :disabled="busy"
                @click="archiveSeason"
              >
                Complete &amp; Archive Season
              </button>
            </div>
          </div>
        </template>

        <template v-else>
          <p class="text-xs text-ink-muted mb-3">
            No active season right now. Start a new season using your default Season Rules below.
          </p>
          <form class="grid grid-cols-1 md:grid-cols-12 gap-3 items-end" @submit.prevent="startNewSeason">
            <div class="md:col-span-5">
              <label class="block text-xs font-semibold mb-1" for="new-season-name">Season Name</label>
              <input
                id="new-season-name"
                v-model="newSeasonName"
                type="text"
                maxlength="64"
                class="ms-input"
                :placeholder="hasAnySeasons ? 'Winter 2027' : 'Season 1'"
              />
            </div>
            <div class="md:col-span-3">
              <label class="block text-xs font-semibold mb-1" for="new-season-weeks">Target Weeks (optional)</label>
              <input
                id="new-season-weeks"
                v-model.number="newTargetWeeks"
                type="number"
                min="1"
                max="104"
                class="ms-input"
                placeholder="8"
              />
            </div>
            <div class="md:col-span-4">
              <button type="submit" class="ms-btn ms-btn-accent w-full" :disabled="busy">
                Start New Season
              </button>
            </div>
            <div v-if="!hasAnySeasons && recentMatches.length > 0" class="md:col-span-12">
              <label class="inline-flex items-center gap-2 text-xs text-ink cursor-pointer">
                <input
                  id="backfill-season-one"
                  v-model="backfillExisting"
                  class="ms-checkbox"
                  type="checkbox"
                />
                <span>Include existing prior League matches in Season 1 (otherwise start fresh from the next match)</span>
              </label>
            </div>
          </form>
        </template>
      </div>

      <!-- Default Season Rules -->
      <div class="ms-card p-3.5 md:p-4 text-ink">
        <h2 class="text-lg font-bold mb-3">League Default Season Rules</h2>
        <div class="grid grid-cols-1 md:grid-cols-12 gap-3">
          <div class="md:col-span-4">
            <label class="block text-xs font-semibold mb-1" for="season-scoring-mode">Season Scoring Mode</label>
            <select
              id="season-scoring-mode"
              v-model.number="defaultRules.scoringMode"
              class="ms-select"
            >
              <option :value="SeasonScoringMode.Cumulative">Cumulative (raw points)</option>
              <option :value="SeasonScoringMode.NightlyPlacementPoints">Nightly Placement Points</option>
            </select>
          </div>
          <div class="md:col-span-4">
            <label class="block text-xs font-semibold mb-1" for="season-drop-weeks">Drop Lowest Weeks</label>
            <input
              id="season-drop-weeks"
              v-model.number="defaultRules.dropLowestWeeks"
              type="number"
              min="0"
              max="20"
              class="ms-input"
            />
          </div>
          <div class="md:col-span-4">
            <label class="block text-xs font-semibold mb-1" for="season-carry-over">Default Roster Carry-Over</label>
            <select
              id="season-carry-over"
              v-model.number="defaultRules.defaultRosterCarryOver"
              class="ms-select"
            >
              <option :value="SeasonRosterCarryOver.CarryOver">Carry Over active teams</option>
              <option :value="SeasonRosterCarryOver.FreshRegistration">Fresh Registration</option>
            </select>
          </div>

          <template v-if="defaultRules.scoringMode === SeasonScoringMode.NightlyPlacementPoints">
            <div class="md:col-span-8">
              <label class="block text-xs font-semibold mb-1" for="placement-points-table">
                Placement Points Table (1st, 2nd, 3rd…)
              </label>
              <input
                id="placement-points-table"
                v-model="placementText"
                type="text"
                class="ms-input"
                placeholder="10, 7, 5, 4, 3, 2, 1"
              />
            </div>
            <div class="md:col-span-4">
              <label class="block text-xs font-semibold mb-1" for="beyond-table-points">Beyond Table Points</label>
              <input
                id="beyond-table-points"
                v-model.number="defaultRules.beyondTablePoints"
                type="number"
                min="0"
                max="1000"
                class="ms-input"
              />
            </div>
          </template>

          <div class="md:col-span-12">
            <div class="text-xs font-semibold mb-1">Tiebreaker Order</div>
            <div class="flex flex-wrap gap-2">
              <div
                v-for="(tb, idx) in defaultRules.tiebreakers"
                :key="tb"
                class="inline-flex items-center gap-1 px-2 py-1 rounded bg-canvas border border-white/15 text-xs"
              >
                <span class="text-accent font-semibold">{{ idx + 1 }}.</span>
                <span class="text-ink">{{ tiebreakerLabels[tb] }}</span>
                <button
                  v-if="idx > 0"
                  type="button"
                  class="ms-btn ms-btn-sm ms-btn-ghost py-0 px-1"
                  aria-label="Move tiebreaker earlier"
                  @click="moveTiebreaker(idx, -1)"
                >
                  &larr;
                </button>
                <button
                  v-if="idx < defaultRules.tiebreakers.length - 1"
                  type="button"
                  class="ms-btn ms-btn-sm ms-btn-ghost py-0 px-1"
                  aria-label="Move tiebreaker later"
                  @click="moveTiebreaker(idx, 1)"
                >
                  &rarr;
                </button>
              </div>
            </div>
          </div>

          <div class="md:col-span-12">
            <button type="button" class="ms-btn ms-btn-sm ms-btn-accent" :disabled="busy" @click="saveDefaultRules">
              Save Default Season Rules
            </button>
          </div>
        </div>
      </div>

      <!-- Admin Match Void / Restore Guardrails -->
      <div class="ms-card p-3.5 md:p-4 text-ink">
        <h2 class="text-lg font-bold mb-2">Match Audit (Void / Restore)</h2>
        <p class="text-xs text-ink-muted mb-3">
          Voiding excludes a match from both Season Standings and the rolling Regular window while keeping the underlying game replay intact.
        </p>

        <div v-if="recentMatches.length === 0" class="text-xs text-ink-muted">
          No completed League matches yet.
        </div>
        <div v-else class="overflow-x-auto">
          <table class="ms-table">
            <thead>
              <tr>
                <th class="text-left">Room</th>
                <th class="text-left">Winner</th>
                <th class="text-left">Status</th>
                <th class="text-left">Action</th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="m in recentMatches" :key="m.roomCode">
                <td class="font-semibold text-accent">{{ m.roomCode }}</td>
                <td>{{ m.winnerName || '—' }}</td>
                <td>
                  <span v-if="m.isVoided" class="ms-badge ms-badge-danger">
                    Voided{{ m.voidReason ? `: ${m.voidReason}` : '' }}
                  </span>
                  <span v-else class="ms-badge" :class="m.countsTowardStandings ? 'ms-badge-success' : 'ms-badge-muted'">
                    {{ m.countsTowardStandings ? 'Standings' : 'Exhibition' }}
                  </span>
                </td>
                <td>
                  <div v-if="!m.isVoided" class="flex gap-2 items-center">
                    <input
                      v-model="voidReasonByRoom[m.roomCode]"
                      type="text"
                      class="ms-input ms-input-sm max-w-[12rem]"
                      placeholder="Reason (optional)"
                    />
                    <button
                      type="button"
                      class="ms-btn ms-btn-sm ms-btn-outline-danger"
                      :disabled="busy"
                      @click="voidMatch(m.roomCode)"
                    >
                      Void
                    </button>
                  </div>
                  <button
                    v-else
                    type="button"
                    class="ms-btn ms-btn-sm ms-btn-outline-info"
                    :disabled="busy"
                    @click="restoreMatch(m.roomCode)"
                  >
                    Restore
                  </button>
                </td>
              </tr>
            </tbody>
          </table>
        </div>
      </div>
    </template>
  </div>
</template>
