<script setup lang="ts">
import { computed, onMounted, ref } from 'vue';
import { useRoute } from 'vue-router';
import LeagueRosterTab from '@/components/leagues/LeagueRosterTab.vue';
import { leaguesApi } from '@/services/leaguesApi';
import { useAuthStore } from '@/stores/useAuthStore';
import { CompetitionFormat } from '@/types/game';
import { type LeagueDetailDto, LeagueMemberRole, type LeagueTeamDto } from '@/types/leagues';

const route = useRoute();
const authStore = useAuthStore();
const slug = computed(() => String(route.params.slug ?? ''));
const league = ref<LeagueDetailDto | null>(null);
const teams = ref<LeagueTeamDto[]>([]);
const loading = ref(true);
const error = ref('');
const activeTab = ref<'standings' | 'roster' | 'matches'>('standings');

const canHost = computed(
  () =>
    league.value?.currentUserRole === LeagueMemberRole.Admin ||
    league.value?.currentUserRole === LeagueMemberRole.Host,
);
const isAdmin = computed(() => league.value?.currentUserRole === LeagueMemberRole.Admin);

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
    await loadTeams();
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
        @refresh="loadTeams"
      />

      <div v-else class="ms-card p-4 text-light opacity-75">
        <p v-if="activeTab === 'standings'" class="mb-0">
          League standings populate automatically after completed matches (Slice 4).
        </p>
        <p v-else class="mb-0">
          Recent completed League matches will appear here after Slice 3.
        </p>
      </div>
    </template>
  </main>
</template>
