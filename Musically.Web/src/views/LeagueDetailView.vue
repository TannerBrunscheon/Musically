<script setup lang="ts">
import { Trophy } from '@lucide/vue';
import { computed, onMounted, ref } from 'vue';
import { useRoute } from 'vue-router';
import LeagueRosterTab from '@/components/leagues/LeagueRosterTab.vue';
import LeagueSeasonHistoryTab from '@/components/leagues/LeagueSeasonHistoryTab.vue';
import { leaguesApi } from '@/services/leaguesApi';
import { seasonsApi } from '@/services/seasonsApi';
import { useAuthStore } from '@/stores/useAuthStore';
import { CompetitionFormat } from '@/types/game';
import { handleTablistKeydown } from '@/utils/tablistKeys';
import {
  type LeagueDetailDto,
  LeagueMemberRole,
  type LeagueRecentMatchDto,
  type LeagueStandingsResponseDto,
  type LeagueTeamDto,
} from '@/types/leagues';
import {
  type SeasonOverviewDto,
  SeasonRosterCarryOver,
  SeasonScoringMode,
} from '@/types/seasons';

const route = useRoute();
const authStore = useAuthStore();
const slug = computed(() => String(route.params.slug ?? ''));
const league = ref<LeagueDetailDto | null>(null);
const teams = ref<LeagueTeamDto[]>([]);
const recentMatches = ref<LeagueRecentMatchDto[]>([]);
const standings = ref<LeagueStandingsResponseDto | null>(null);
const seasonOverview = ref<SeasonOverviewDto | null>(null);
const loading = ref(true);
const error = ref('');
const registeringSeason = ref(false);
const seasonRegisterMessage = ref('');
const activeTab = ref<'standings' | 'roster' | 'matches' | 'history'>('standings');
const seasonsEnabled = computed(() => Boolean(league.value?.settings.seasonsEnabled));
const availableTabs = computed<readonly ('standings' | 'roster' | 'matches' | 'history')[]>(() =>
  seasonsEnabled.value
    ? ['standings', 'roster', 'matches', 'history']
    : ['standings', 'roster', 'matches'],
);

function handleLeagueTabKeydown(event: KeyboardEvent): void {
  handleTablistKeydown(event, availableTabs.value, activeTab.value, (next) => {
    activeTab.value = next;
  });
}
const openSeason = computed(() => (seasonsEnabled.value ? seasonOverview.value?.openSeason ?? null : null));
const defendingChampions = computed(() =>
  seasonsEnabled.value ? seasonOverview.value?.defendingChampions ?? [] : [],
);
const canRegisterForOpenSeason = computed(
  () =>
    Boolean(authStore.user?.userId) &&
    Boolean(openSeason.value) &&
    openSeason.value?.season.rules.defaultRosterCarryOver === SeasonRosterCarryOver.FreshRegistration,
);

const canHost = computed(
  () =>
    league.value?.currentUserRole === LeagueMemberRole.Admin ||
    league.value?.currentUserRole === LeagueMemberRole.Host,
);
const isAdmin = computed(() => league.value?.currentUserRole === LeagueMemberRole.Admin);

const regularUserLabels = computed<Record<string, string>>(() => {
  const map: Record<string, string> = {};
  if (!standings.value?.regularsEnabled) {
    return map;
  }
  for (const entry of standings.value.entries) {
    if (entry.entityType === 0 && entry.isRegular && entry.regularLabel) {
      map[entry.entityId] = entry.regularLabel;
    }
    for (const member of entry.activeMembers) {
      if (member.isRegular && member.regularLabel) {
        map[member.userId] = member.regularLabel;
      }
    }
  }
  return map;
});

async function loadTeams() {
  if (!league.value || league.value.settings.competitionFormat !== CompetitionFormat.Teams) {
    teams.value = [];
    return;
  }
  teams.value = await leaguesApi.listTeams(slug.value);
}

async function load() {
  loading.value = true;
  error.value = '';
  try {
    league.value = await leaguesApi.getBySlug(slug.value);
    const [, matches, standingsRes] = await Promise.all([
      loadTeams(),
      leaguesApi.listRecentMatches(slug.value),
      leaguesApi.getStandings(slug.value),
    ]);
    recentMatches.value = matches;
    standings.value = standingsRes;
    if (league.value.settings.seasonsEnabled) {
      seasonOverview.value = await seasonsApi.getOverview(slug.value);
    } else {
      seasonOverview.value = null;
    }
  } catch (err) {
    error.value = err instanceof Error ? err.message : 'League not found.';
  } finally {
    loading.value = false;
  }
}

async function registerForSeason() {
  if (!openSeason.value || !league.value) return;
  registeringSeason.value = true;
  seasonRegisterMessage.value = '';
  try {
    let teamId: string | undefined;
    if (league.value.settings.competitionFormat === CompetitionFormat.Teams && authStore.user?.userId) {
      const myTeam = teams.value.find((t) =>
        t.members.some((m) => m.userId === authStore.user?.userId),
      );
      teamId = myTeam?.teamId;
    }
    await seasonsApi.registerRoster(league.value.slug, openSeason.value.season.seasonId, teamId);
    seasonRegisterMessage.value = 'Registered for the current season!';
    seasonOverview.value = await seasonsApi.getOverview(slug.value);
  } catch (err) {
    seasonRegisterMessage.value = err instanceof Error ? err.message : 'Could not register.';
  } finally {
    registeringSeason.value = false;
  }
}

onMounted(load);
</script>

<template>
  <div class="w-full max-w-6xl mx-auto py-2 text-ink">
    <div v-if="loading" class="text-ink-muted">Loading league…</div>
    <div v-else-if="error || !league" class="ms-alert ms-alert-danger">{{ error || 'League not found.' }}</div>
    <template v-else>
      <div class="flex flex-wrap items-center justify-between gap-2 mb-4">
        <div>
          <h1 class="text-2xl font-bold mb-1">{{ league.name }}</h1>
          <div class="flex flex-wrap gap-2 items-center text-xs text-ink-muted">
            <span class="ms-badge ms-badge-muted">
              {{ league.settings.competitionFormat === CompetitionFormat.Teams ? 'Team League' : 'Solo League' }}
            </span>
            <span v-if="openSeason" class="ms-badge ms-badge-info">
              Season {{ openSeason.season.seasonNumber }}: {{ openSeason.season.name }}
            </span>
            <span v-if="defendingChampions.length > 0" class="ms-badge ms-badge-accent">
              <Trophy :size="12" aria-hidden="true" />
              <span>
                Defending Champ{{ defendingChampions.length > 1 ? 's' : '' }}:
                {{ defendingChampions.map((c) => c.entityName).join(', ') }}
              </span>
            </span>
            <span v-if="league.settings.regularsEnabled">
              {{ league.settings.regularDisplayLabel }}: {{ league.settings.regularPercent }}% of last {{ league.settings.regularWindowSize }} games
            </span>
          </div>
        </div>
        <div class="flex gap-2">
          <RouterLink
            v-if="canHost"
            :to="{ path: '/host', query: { league: league.slug } }"
            class="ms-btn ms-btn-accent"
          >
            Create League Match
          </RouterLink>
          <RouterLink
            v-if="isAdmin"
            :to="`/leagues/${league.slug}/manage`"
            class="ms-btn ms-btn-outline-light"
          >
            Manage
          </RouterLink>
        </div>
      </div>

      <div
        class="ms-tab-bar ms-tabs-scroll mb-3"
        role="tablist"
        aria-label="League sections"
        @keydown="handleLeagueTabKeydown"
      >
        <button
          type="button"
          role="tab"
          class="ms-tab-btn shrink-0"
          :class="{ 'ms-tab-btn--active': activeTab === 'standings' }"
          :aria-selected="activeTab === 'standings'"
          :tabindex="activeTab === 'standings' ? 0 : -1"
          @click="activeTab = 'standings'"
        >
          Standings
        </button>
        <button
          type="button"
          role="tab"
          class="ms-tab-btn shrink-0"
          :class="{ 'ms-tab-btn--active': activeTab === 'roster' }"
          :aria-selected="activeTab === 'roster'"
          :tabindex="activeTab === 'roster' ? 0 : -1"
          @click="activeTab = 'roster'"
        >
          Roster
        </button>
        <button
          type="button"
          role="tab"
          class="ms-tab-btn shrink-0"
          :class="{ 'ms-tab-btn--active': activeTab === 'matches' }"
          :aria-selected="activeTab === 'matches'"
          :tabindex="activeTab === 'matches' ? 0 : -1"
          @click="activeTab = 'matches'"
        >
          Recent Matches
        </button>
        <button
          v-if="seasonsEnabled"
          type="button"
          role="tab"
          class="ms-tab-btn shrink-0"
          :class="{ 'ms-tab-btn--active': activeTab === 'history' }"
          :aria-selected="activeTab === 'history'"
          :tabindex="activeTab === 'history' ? 0 : -1"
          @click="activeTab = 'history'"
        >
          Season History
        </button>
      </div>

      <LeagueSeasonHistoryTab
        v-if="activeTab === 'history' && seasonsEnabled"
        :slug="league.slug"
        :seasons="seasonOverview?.seasons ?? []"
      />

      <div v-else-if="activeTab === 'roster'" class="flex flex-col gap-3">
        <div
          v-if="openSeason && canRegisterForOpenSeason"
          class="ms-card p-3 flex flex-wrap items-center justify-between gap-2"
        >
          <div class="text-xs text-ink">
            <strong>{{ openSeason.season.name }}</strong> uses Fresh Registration — opt in to join this season's roster.
          </div>
          <button
            type="button"
            class="ms-btn ms-btn-sm ms-btn-accent"
            :disabled="registeringSeason"
            @click="registerForSeason"
          >
            Register for Season
          </button>
        </div>
        <div v-if="seasonRegisterMessage" class="ms-alert ms-alert-info py-2 text-xs mb-0">
          {{ seasonRegisterMessage }}
        </div>
        <LeagueRosterTab
          :league="league"
          :teams="teams"
          :current-user-id="authStore.user?.userId ?? null"
          :regular-user-labels="regularUserLabels"
          @refresh="loadTeams"
        />
      </div>

      <div v-else-if="activeTab === 'matches'" class="ms-card p-3.5 md:p-4 text-ink">
        <div v-if="recentMatches.length === 0" class="text-ink-muted text-center py-4">
          No completed League matches yet.
        </div>
        <div v-else class="overflow-x-auto" tabindex="0" role="region" aria-label="Recent league matches">
          <table class="ms-table">
            <caption class="sr-only">Recent completed league matches</caption>
            <thead>
              <tr>
                <th scope="col" class="text-left">Room</th>
                <th scope="col" class="text-left">Winner</th>
                <th scope="col" class="text-right">Points</th>
                <th scope="col" class="text-right">Entries</th>
                <th scope="col" class="text-left">Type</th>
                <th scope="col" class="text-right">Played</th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="match in recentMatches" :key="match.roomCode">
                <td>
                  <RouterLink :to="`/replay/${match.roomCode}`" class="text-accent no-underline font-semibold hover:underline">
                    {{ match.roomCode }}
                  </RouterLink>
                </td>
                <td>{{ match.winnerName || '—' }}</td>
                <td class="text-right tabular-nums">{{ match.winnerPoints.toLocaleString() }}</td>
                <td class="text-right tabular-nums">{{ match.entryCount }}</td>
                <td>
                  <span class="ms-badge" :class="match.countsTowardStandings ? 'ms-badge-success' : 'ms-badge-muted'">
                    {{ match.countsTowardStandings ? 'Standings' : 'Exhibition' }}
                  </span>
                </td>
                <td class="text-right text-xs text-ink-muted">
                  {{ new Date(match.playedAtUtc).toLocaleDateString() }}
                </td>
              </tr>
            </tbody>
          </table>
        </div>
      </div>

      <div v-else-if="seasonsEnabled && openSeason" class="ms-card p-3.5 md:p-4 text-ink">
        <div class="flex flex-wrap justify-between items-center gap-2 mb-3 text-xs text-ink-muted">
          <span>
            Active Season Leaderboard · {{ openSeason.standings.completedCountedMatches }} counted match{{ openSeason.standings.completedCountedMatches === 1 ? '' : 'es' }}
            <template v-if="openSeason.season.rules.scoringMode === SeasonScoringMode.NightlyPlacementPoints">
              · Nightly Placement Points
            </template>
            <template v-if="openSeason.season.rules.dropLowestWeeks > 0">
              · Best {{ openSeason.standings.keptMatchesCount }} of {{ openSeason.standings.completedCountedMatches }}
            </template>
          </span>
          <span v-if="openSeason.standings.regularsEnabled">
            {{ openSeason.standings.regularDisplayLabel }} window: last {{ openSeason.standings.completedRegularWindowGames }} eligible game{{ openSeason.standings.completedRegularWindowGames === 1 ? '' : 's' }}
          </span>
        </div>
        <div v-if="openSeason.standings.entries.length === 0" class="text-ink-muted text-center py-4">
          No season standings yet. Completed counted matches in {{ openSeason.season.name }} will appear here automatically.
        </div>
        <div v-else class="overflow-x-auto" tabindex="0" role="region" aria-label="Active season standings">
          <table class="ms-table">
            <caption class="sr-only">Active season standings leaderboard</caption>
            <thead>
              <tr>
                <th scope="col" class="text-left w-14">#</th>
                <th scope="col" class="text-left">{{ league.settings.competitionFormat === CompetitionFormat.Teams ? 'Team' : 'Player' }}</th>
                <th scope="col" class="text-right">Games</th>
                <th scope="col" class="text-right">Wins</th>
                <th scope="col" class="text-right">Avg Pts</th>
                <th scope="col" class="text-right">Season Pts</th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="entry in openSeason.standings.entries" :key="entry.entityId">
                <td class="font-bold text-accent tabular-nums">{{ entry.rank }}</td>
                <td>
                  <div class="flex flex-wrap items-center gap-2">
                    <span class="font-semibold">{{ entry.entityName }}</span>
                    <span v-if="entry.isSoloEntity" class="ms-badge ms-badge-muted">Solo</span>
                    <span v-if="entry.isRegular && entry.regularLabel" class="ms-badge ms-badge-info">
                      {{ entry.regularLabel }}
                    </span>
                  </div>
                  <div
                    v-if="entry.activeMembers.length > 0"
                    class="text-xs text-ink-muted flex flex-wrap gap-2 mt-1"
                  >
                    <span v-for="member in entry.activeMembers" :key="member.userId">
                      {{ member.displayName }}
                    </span>
                  </div>
                </td>
                <td class="text-right tabular-nums">{{ entry.gamesPlayed }}</td>
                <td class="text-right tabular-nums">{{ entry.wins }}</td>
                <td class="text-right tabular-nums">{{ entry.averagePoints.toLocaleString() }}</td>
                <td class="text-right font-semibold text-accent tabular-nums">{{ entry.seasonPoints.toLocaleString() }}</td>
              </tr>
            </tbody>
          </table>
        </div>
      </div>

      <div v-else class="ms-card p-3.5 md:p-4 text-ink">
        <div
          v-if="!standings || standings.entries.length === 0"
          class="text-ink-muted text-center py-4"
        >
          No standings yet. Completed League matches that count toward standings will appear here automatically.
        </div>
        <div v-else>
          <div class="flex flex-wrap justify-between items-center gap-2 mb-3 text-xs text-ink-muted">
            <span>
              {{ standings.completedStandingsGames }} standings match{{ standings.completedStandingsGames === 1 ? '' : 'es' }} completed
            </span>
            <span v-if="standings.regularsEnabled">
              {{ standings.regularDisplayLabel }} window: last {{ standings.completedRegularWindowGames }} eligible game{{ standings.completedRegularWindowGames === 1 ? '' : 's' }}
            </span>
          </div>
          <div class="overflow-x-auto" tabindex="0" role="region" aria-label="League standings">
            <table class="ms-table">
              <caption class="sr-only">All-time league standings leaderboard</caption>
              <thead>
                <tr>
                  <th scope="col" class="text-left w-14">#</th>
                  <th scope="col" class="text-left">{{ league.settings.competitionFormat === CompetitionFormat.Teams ? 'Team' : 'Player' }}</th>
                  <th scope="col" class="text-right">Games</th>
                  <th scope="col" class="text-right">Wins</th>
                  <th scope="col" class="text-right">Avg Pts</th>
                  <th scope="col" class="text-right">Total Pts</th>
                </tr>
              </thead>
              <tbody>
                <tr v-for="entry in standings.entries" :key="entry.entityId">
                  <td class="font-bold text-accent tabular-nums">{{ entry.rank }}</td>
                  <td>
                    <div class="flex flex-wrap items-center gap-2">
                      <span class="font-semibold">{{ entry.entityName }}</span>
                      <span v-if="entry.isSoloEntity" class="ms-badge ms-badge-muted">Solo</span>
                      <span v-if="entry.isRegular && entry.regularLabel" class="ms-badge ms-badge-info">
                        {{ entry.regularLabel }}
                      </span>
                    </div>
                    <div
                      v-if="entry.activeMembers.length > 0"
                      class="text-xs text-ink-muted flex flex-wrap gap-2 mt-1"
                    >
                      <span
                        v-for="member in entry.activeMembers"
                        :key="member.userId"
                        class="inline-flex items-center gap-1"
                      >
                        <span>{{ member.displayName }}</span>
                        <span v-if="member.isRegular && member.regularLabel" class="ms-badge ms-badge-info">
                          {{ member.regularLabel }}
                        </span>
                      </span>
                    </div>
                  </td>
                  <td class="text-right tabular-nums">{{ entry.gamesPlayed }}</td>
                  <td class="text-right tabular-nums">{{ entry.wins }}</td>
                  <td class="text-right tabular-nums">{{ entry.averagePoints.toLocaleString() }}</td>
                  <td class="text-right font-semibold text-accent tabular-nums">{{ entry.totalPoints.toLocaleString() }}</td>
                </tr>
              </tbody>
            </table>
          </div>
        </div>
      </div>
    </template>
  </div>
</template>
