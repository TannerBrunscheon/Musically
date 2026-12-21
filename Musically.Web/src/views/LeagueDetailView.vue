<script setup lang="ts">
import { computed, onMounted, ref } from 'vue';
import { useRoute } from 'vue-router';
import LeagueRosterTab from '@/components/leagues/LeagueRosterTab.vue';
import { leaguesApi } from '@/services/leaguesApi';
import { useAuthStore } from '@/stores/useAuthStore';
import { CompetitionFormat } from '@/types/game';
import {
  type LeagueDetailDto,
  LeagueMemberRole,
  type LeagueRecentMatchDto,
  type LeagueStandingsResponseDto,
  type LeagueTeamDto,
} from '@/types/leagues';

const route = useRoute();
const authStore = useAuthStore();
const slug = computed(() => String(route.params.slug ?? ''));
const league = ref<LeagueDetailDto | null>(null);
const teams = ref<LeagueTeamDto[]>([]);
const recentMatches = ref<LeagueRecentMatchDto[]>([]);
const standings = ref<LeagueStandingsResponseDto | null>(null);
const loading = ref(true);
const error = ref('');
const activeTab = ref<'standings' | 'roster' | 'matches'>('standings');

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
  } catch (err) {
    error.value = err instanceof Error ? err.message : 'League not found.';
  } finally {
    loading.value = false;
  }
}

onMounted(load);
</script>

<template>
  <main class="container py-4 text-light">
    <div v-if="loading" class="text-secondary">Loading league…</div>
    <div v-else-if="error || !league" class="alert alert-danger">{{ error || 'League not found.' }}</div>
    <template v-else>
      <div class="d-flex flex-wrap align-items-center justify-content-between gap-2 mb-4">
        <div>
          <h1 class="h3 mb-1">{{ league.name }}</h1>
          <div class="d-flex gap-2 align-items-center small text-light opacity-75">
            <span class="badge bg-secondary">
              {{ league.settings.competitionFormat === CompetitionFormat.Teams ? 'Team League' : 'Solo League' }}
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

      <ul class="nav nav-tabs border-secondary mb-3">
        <li class="nav-item">
          <button
            type="button"
            class="nav-link"
            :class="activeTab === 'standings' ? 'active bg-dark text-warning border-secondary' : 'text-light'"
            @click="activeTab = 'standings'"
          >
            Standings
          </button>
        </li>
        <li class="nav-item">
          <button
            type="button"
            class="nav-link"
            :class="activeTab === 'roster' ? 'active bg-dark text-warning border-secondary' : 'text-light'"
            @click="activeTab = 'roster'"
          >
            Roster
          </button>
        </li>
        <li class="nav-item">
          <button
            type="button"
            class="nav-link"
            :class="activeTab === 'matches' ? 'active bg-dark text-warning border-secondary' : 'text-light'"
            @click="activeTab = 'matches'"
          >
            Recent Matches
          </button>
        </li>
      </ul>

      <LeagueRosterTab
        v-if="activeTab === 'roster'"
        :league="league"
        :teams="teams"
        :current-user-id="authStore.user?.userId ?? null"
        :regular-user-labels="regularUserLabels"
        @refresh="loadTeams"
      />

      <div v-else-if="activeTab === 'matches'" class="ms-card p-3 p-md-4 text-light">
        <div v-if="recentMatches.length === 0" class="text-body-secondary text-center py-3">
          No completed League matches yet.
        </div>
        <div v-else class="table-responsive">
          <table class="table table-dark table-sm align-middle mb-0">
            <thead>
              <tr>
                <th>Room</th>
                <th>Winner</th>
                <th class="text-end">Points</th>
                <th class="text-end">Entries</th>
                <th>Type</th>
                <th class="text-end">Played</th>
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
          <div class="table-responsive">
            <table class="table table-dark table-sm align-middle mb-0">
              <thead>
                <tr>
                  <th style="width: 3.5rem">#</th>
                  <th>{{ league.settings.competitionFormat === CompetitionFormat.Teams ? 'Team' : 'Player' }}</th>
                  <th class="text-end">Games</th>
                  <th class="text-end">Wins</th>
                  <th class="text-end">Avg Pts</th>
                  <th class="text-end">Total Pts</th>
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
  </main>
</template>
