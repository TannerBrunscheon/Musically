<script setup lang="ts">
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
  <div class="container py-4 text-light">
    <div v-if="loading" class="text-secondary">Loading league…</div>
    <div v-else-if="error || !league" class="alert alert-danger">{{ error || 'League not found.' }}</div>
    <template v-else>
      <div class="d-flex flex-wrap align-items-center justify-content-between gap-2 mb-4">
        <div>
          <h1 class="h3 mb-1">{{ league.name }}</h1>
          <div class="d-flex flex-wrap gap-2 align-items-center small text-light opacity-75">
            <span class="badge bg-secondary">
              {{ league.settings.competitionFormat === CompetitionFormat.Teams ? 'Team League' : 'Solo League' }}
            </span>
            <span v-if="openSeason" class="badge bg-info text-dark">
              Season {{ openSeason.season.seasonNumber }}: {{ openSeason.season.name }}
            </span>
            <span v-if="defendingChampions.length > 0" class="badge bg-warning text-dark">
              <i class="bi bi-trophy-fill me-1"></i>Defending Champ{{ defendingChampions.length > 1 ? 's' : '' }}:
              {{ defendingChampions.map((c) => c.entityName).join(', ') }}
            </span>
            <span v-if="league.settings.regularsEnabled">
              {{ league.settings.regularDisplayLabel }}: {{ league.settings.regularPercent }}% of last {{ league.settings.regularWindowSize }} games
            </span>
          </div>
        </div>
        <div class="d-flex gap-2">
          <RouterLink
            v-if="canHost"
            :to="{ path: '/host', query: { league: league.slug } }"
            class="btn btn-warning fw-semibold"
          >
            Create League Match
          </RouterLink>
          <RouterLink
            v-if="isAdmin"
            :to="`/leagues/${league.slug}/manage`"
            class="btn btn-outline-light"
          >
            Manage
          </RouterLink>
        </div>
      </div>

      <ul
        class="nav nav-tabs border-secondary mb-3 ms-tabs-scroll"
        role="tablist"
        aria-label="League sections"
        @keydown="handleLeagueTabKeydown"
      >
        <li class="nav-item" role="presentation">
          <button
            type="button"
            role="tab"
            class="nav-link"
            :class="activeTab === 'standings' ? 'active bg-dark text-warning border-secondary' : 'text-light'"
            :aria-selected="activeTab === 'standings'"
            :tabindex="activeTab === 'standings' ? 0 : -1"
            @click="activeTab = 'standings'"
          >
            Standings
          </button>
        </li>
        <li class="nav-item" role="presentation">
          <button
            type="button"
            role="tab"
            class="nav-link"
            :class="activeTab === 'roster' ? 'active bg-dark text-warning border-secondary' : 'text-light'"
            :aria-selected="activeTab === 'roster'"
            :tabindex="activeTab === 'roster' ? 0 : -1"
            @click="activeTab = 'roster'"
          >
            Roster
          </button>
        </li>
        <li class="nav-item" role="presentation">
          <button
            type="button"
            role="tab"
            class="nav-link"
            :class="activeTab === 'matches' ? 'active bg-dark text-warning border-secondary' : 'text-light'"
            :aria-selected="activeTab === 'matches'"
            :tabindex="activeTab === 'matches' ? 0 : -1"
            @click="activeTab = 'matches'"
          >
            Recent Matches
          </button>
        </li>
        <li v-if="seasonsEnabled" class="nav-item" role="presentation">
          <button
            type="button"
            role="tab"
            class="nav-link"
            :class="activeTab === 'history' ? 'active bg-dark text-warning border-secondary' : 'text-light'"
            :aria-selected="activeTab === 'history'"
            :tabindex="activeTab === 'history' ? 0 : -1"
            @click="activeTab = 'history'"
          >
            Season History
          </button>
        </li>
      </ul>

      <LeagueSeasonHistoryTab
        v-if="activeTab === 'history' && seasonsEnabled"
        :slug="league.slug"
        :seasons="seasonOverview?.seasons ?? []"
      />

      <div v-else-if="activeTab === 'roster'" class="d-flex flex-column gap-3">
        <div
          v-if="openSeason && canRegisterForOpenSeason"
          class="ms-card p-3 d-flex flex-wrap align-items-center justify-content-between gap-2"
        >
          <div class="small text-light">
            <strong>{{ openSeason.season.name }}</strong> uses Fresh Registration — opt in to join this season's roster.
          </div>
          <button
            type="button"
            class="btn btn-warning btn-sm fw-semibold text-dark"
            :disabled="registeringSeason"
            @click="registerForSeason"
          >
            Register for Season
          </button>
        </div>
        <div v-if="seasonRegisterMessage" class="alert alert-info py-2 small mb-0">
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

      <div v-else-if="activeTab === 'matches'" class="ms-card p-3 p-md-4 text-light">
        <div v-if="recentMatches.length === 0" class="text-body-secondary text-center py-3">
          No completed League matches yet.
        </div>
        <div v-else class="table-responsive" tabindex="0" role="region" aria-label="Recent league matches">
          <table class="table table-dark table-sm align-middle mb-0">
            <caption class="visually-hidden">Recent completed league matches</caption>
            <thead>
              <tr>
                <th scope="col">Room</th>
                <th scope="col">Winner</th>
                <th scope="col" class="text-end">Points</th>
                <th scope="col" class="text-end">Entries</th>
                <th scope="col">Type</th>
                <th scope="col" class="text-end">Played</th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="match in recentMatches" :key="match.roomCode">
                <td>
                  <RouterLink :to="`/replay/${match.roomCode}`" class="text-warning text-decoration-none fw-semibold">
                    {{ match.roomCode }}
                  </RouterLink>
                </td>
                <td>{{ match.winnerName || '—' }}</td>
                <td class="text-end">{{ match.winnerPoints.toLocaleString() }}</td>
                <td class="text-end">{{ match.entryCount }}</td>
                <td>
                  <span class="badge" :class="match.countsTowardStandings ? 'bg-success' : 'bg-secondary'">
                    {{ match.countsTowardStandings ? 'Standings' : 'Exhibition' }}
                  </span>
                </td>
                <td class="text-end small text-body-secondary">
                  {{ new Date(match.playedAtUtc).toLocaleDateString() }}
                </td>
              </tr>
            </tbody>
          </table>
        </div>
      </div>

      <div v-else-if="seasonsEnabled && openSeason" class="ms-card p-3 p-md-4 text-light">
        <div class="d-flex flex-wrap justify-content-between align-items-center gap-2 mb-3 small text-light opacity-75">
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
        <div v-if="openSeason.standings.entries.length === 0" class="text-light opacity-75 text-center py-3">
          No season standings yet. Completed counted matches in {{ openSeason.season.name }} will appear here automatically.
        </div>
        <div v-else class="table-responsive" tabindex="0" role="region" aria-label="Active season standings">
          <table class="table table-dark table-sm align-middle mb-0">
            <caption class="visually-hidden">Active season standings leaderboard</caption>
            <thead>
              <tr>
                <th scope="col" style="width: 3.5rem">#</th>
                <th scope="col">{{ league.settings.competitionFormat === CompetitionFormat.Teams ? 'Team' : 'Player' }}</th>
                <th scope="col" class="text-end">Games</th>
                <th scope="col" class="text-end">Wins</th>
                <th scope="col" class="text-end">Avg Pts</th>
                <th scope="col" class="text-end">Season Pts</th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="entry in openSeason.standings.entries" :key="entry.entityId">
                <td class="fw-bold text-warning">{{ entry.rank }}</td>
                <td>
                  <div class="d-flex flex-wrap align-items-center gap-2">
                    <span class="fw-semibold">{{ entry.entityName }}</span>
                    <span v-if="entry.isSoloEntity" class="badge bg-secondary">Solo</span>
                    <span v-if="entry.isRegular && entry.regularLabel" class="badge text-bg-info">
                      {{ entry.regularLabel }}
                    </span>
                  </div>
                  <div
                    v-if="entry.activeMembers.length > 0"
                    class="small text-light opacity-75 d-flex flex-wrap gap-2 mt-1"
                  >
                    <span v-for="member in entry.activeMembers" :key="member.userId">
                      {{ member.displayName }}
                    </span>
                  </div>
                </td>
                <td class="text-end">{{ entry.gamesPlayed }}</td>
                <td class="text-end">{{ entry.wins }}</td>
                <td class="text-end">{{ entry.averagePoints.toLocaleString() }}</td>
                <td class="text-end fw-semibold text-warning">{{ entry.seasonPoints.toLocaleString() }}</td>
              </tr>
            </tbody>
          </table>
        </div>
      </div>

      <div v-else class="ms-card p-3 p-md-4 text-light">
        <div
          v-if="!standings || standings.entries.length === 0"
          class="text-body-secondary text-center py-3"
        >
          No standings yet. Completed League matches that count toward standings will appear here automatically.
        </div>
        <div v-else>
          <div class="d-flex flex-wrap justify-content-between align-items-center gap-2 mb-3 small text-body-secondary">
            <span>
              {{ standings.completedStandingsGames }} standings match{{ standings.completedStandingsGames === 1 ? '' : 'es' }} completed
            </span>
            <span v-if="standings.regularsEnabled">
              {{ standings.regularDisplayLabel }} window: last {{ standings.completedRegularWindowGames }} eligible game{{ standings.completedRegularWindowGames === 1 ? '' : 's' }}
            </span>
          </div>
          <div class="table-responsive" tabindex="0" role="region" aria-label="League standings">
            <table class="table table-dark table-sm align-middle mb-0">
              <caption class="visually-hidden">All-time league standings leaderboard</caption>
              <thead>
                <tr>
                  <th scope="col" style="width: 3.5rem">#</th>
                  <th scope="col">{{ league.settings.competitionFormat === CompetitionFormat.Teams ? 'Team' : 'Player' }}</th>
                  <th scope="col" class="text-end">Games</th>
                  <th scope="col" class="text-end">Wins</th>
                  <th scope="col" class="text-end">Avg Pts</th>
                  <th scope="col" class="text-end">Total Pts</th>
                </tr>
              </thead>
              <tbody>
                <tr v-for="entry in standings.entries" :key="entry.entityId">
                  <td class="fw-bold text-warning">{{ entry.rank }}</td>
                  <td>
                    <div class="d-flex flex-wrap align-items-center gap-2">
                      <span class="fw-semibold">{{ entry.entityName }}</span>
                      <span v-if="entry.isSoloEntity" class="badge bg-secondary">Solo</span>
                      <span v-if="entry.isRegular && entry.regularLabel" class="badge text-bg-info">
                        {{ entry.regularLabel }}
                      </span>
                    </div>
                    <div
                      v-if="entry.activeMembers.length > 0"
                      class="small text-body-secondary d-flex flex-wrap gap-2 mt-1"
                    >
                      <span
                        v-for="member in entry.activeMembers"
                        :key="member.userId"
                        class="d-inline-flex align-items-center gap-1"
                      >
                        <span>{{ member.displayName }}</span>
                        <span v-if="member.isRegular && member.regularLabel" class="badge bg-info text-dark">
                          {{ member.regularLabel }}
                        </span>
                      </span>
                    </div>
                  </td>
                  <td class="text-end">{{ entry.gamesPlayed }}</td>
                  <td class="text-end">{{ entry.wins }}</td>
                  <td class="text-end">{{ entry.averagePoints.toLocaleString() }}</td>
                  <td class="text-end fw-semibold text-warning">{{ entry.totalPoints.toLocaleString() }}</td>
                </tr>
              </tbody>
            </table>
          </div>
        </div>
      </div>
    </template>
  </div>
</template>
