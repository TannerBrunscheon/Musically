<script setup lang="ts">
import { onMounted, ref } from 'vue';
import { useRouter } from 'vue-router';
import { leaguesApi } from '@/services/leaguesApi';
import { CompetitionFormat } from '@/types/game';
import {
  DEFAULT_LEAGUE_SETTINGS,
  LeagueMemberRole,
  type LeagueSummaryDto,
} from '@/types/leagues';

const router = useRouter();
const leagues = ref<LeagueSummaryDto[]>([]);
const loading = ref(true);
const error = ref('');
const showCreate = ref(false);
const newName = ref('');
const newFormat = ref<CompetitionFormat>(CompetitionFormat.Solo);
const creating = ref(false);

async function load() {
  loading.value = true;
  error.value = '';
  try {
    leagues.value = await leaguesApi.listMine();
  } catch (err) {
    error.value = err instanceof Error ? err.message : 'Sign in to view and manage your Leagues.';
  } finally {
    loading.value = false;
  }
}

async function createLeague() {
  if (!newName.value.trim()) return;
  creating.value = true;
  error.value = '';
  try {
    const created = await leaguesApi.create({
      name: newName.value.trim(),
      settings: {
        ...DEFAULT_LEAGUE_SETTINGS,
        competitionFormat: newFormat.value,
      },
    });
    await router.push({ path: `/leagues/${created.slug}/manage`, query: { setup: '1' } });
  } catch (err) {
    error.value = err instanceof Error ? err.message : 'Could not create league.';
  } finally {
    creating.value = false;
  }
}

onMounted(load);
</script>

<template>
  <main class="container py-4 text-light">
    <div class="d-flex align-items-center justify-content-between mb-4">
      <div>
        <h1 class="h3 mb-1">Weekly Leagues</h1>
        <p class="text-light opacity-75 small mb-0">Recurring trivia series with persistent standings, rosters, and co-hosts.</p>
      </div>
      <button type="button" class="btn btn-warning fw-semibold" @click="showCreate = !showCreate">
        {{ showCreate ? 'Cancel' : 'Create League' }}
      </button>
    </div>

    <div v-if="error" class="alert alert-danger small">{{ error }}</div>

    <form v-if="showCreate" class="ms-card border-warning p-3 p-md-4 mb-4 text-light" @submit.prevent="createLeague">
      <h2 class="h6 fw-semibold text-light mb-3">New Weekly League</h2>
      <div class="row g-2 align-items-end">
        <div class="col-md-6">
          <label class="form-label small text-light" for="new-league-name">League Name</label>
          <input
            id="new-league-name"
            v-model="newName"
            type="text"
            maxlength="80"
            class="form-control form-control-sm bg-black text-light border-secondary"
            placeholder="Taproom Tuesday Trivia"
            required
          />
        </div>
        <div class="col-md-4">
          <label class="form-label small text-light" for="new-league-format">Format</label>
          <select
            id="new-league-format"
            v-model.number="newFormat"
            class="form-select form-select-sm bg-black text-light border-secondary"
          >
            <option :value="CompetitionFormat.Solo">Solo League</option>
            <option :value="CompetitionFormat.Teams">Team League</option>
          </select>
        </div>
        <div class="col-md-2">
          <button type="submit" class="btn btn-warning text-dark btn-sm w-100 fw-semibold" :disabled="creating">
            {{ creating ? 'Creating…' : 'Create' }}
          </button>
        </div>
      </div>
    </form>

    <div v-if="loading" class="text-light opacity-75">Loading leagues…</div>
    <div v-else-if="leagues.length === 0" class="ms-card p-4 text-center text-light opacity-75">
      No leagues yet. Create one to get started.
    </div>
    <div v-else class="row g-3">
      <div v-for="league in leagues" :key="league.leagueId" class="col-md-6 col-lg-4">
        <div class="ms-card h-100 p-3 text-light">
          <div class="d-flex justify-content-between align-items-start mb-2">
            <h2 class="h5 mb-0">{{ league.name }}</h2>
            <span class="badge bg-secondary">
              {{ league.settings.competitionFormat === CompetitionFormat.Teams ? 'Team' : 'Solo' }}
            </span>
          </div>
          <div class="small text-secondary mb-3">/{{ league.slug }}</div>
          <div class="d-flex gap-2 mt-auto">
            <RouterLink :to="`/leagues/${league.slug}`" class="btn btn-outline-light btn-sm flex-grow-1">
              Open
            </RouterLink>
            <RouterLink
              v-if="league.currentUserRole === LeagueMemberRole.Admin"
              :to="`/leagues/${league.slug}/manage`"
              class="btn btn-outline-warning btn-sm"
            >
              Manage
            </RouterLink>
          </div>
        </div>
      </div>
    </div>
  </main>
</template>
