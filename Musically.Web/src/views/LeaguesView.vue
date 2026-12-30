<script setup lang="ts">
import { LogIn, Trophy } from '@lucide/vue';
import { onMounted, ref, watch } from 'vue';
import { useRouter } from 'vue-router';
import { leaguesApi } from '@/services/leaguesApi';
import { useAuthStore } from '@/stores/useAuthStore';
import { CompetitionFormat } from '@/types/game';
import {
  DEFAULT_LEAGUE_SETTINGS,
  LeagueMemberRole,
  type LeagueSummaryDto,
} from '@/types/leagues';

const router = useRouter();
const authStore = useAuthStore();
const leagues = ref<LeagueSummaryDto[]>([]);
const loading = ref(false);
const error = ref('');
const showCreate = ref(false);
const newName = ref('');
const newFormat = ref<CompetitionFormat>(CompetitionFormat.Solo);
const creating = ref(false);

async function load() {
  if (!authStore.isAuthenticated) {
    return;
  }
  loading.value = true;
  error.value = '';
  try {
    leagues.value = await leaguesApi.listMine();
  } catch (err) {
    error.value = err instanceof Error ? err.message : 'Unable to load your leagues.';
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

watch(
  () => authStore.isAuthenticated,
  (isAuth) => {
    if (isAuth) {
      void load();
    }
  },
);

onMounted(async () => {
  if (!authStore.initialized) {
    await authStore.fetchMe();
  }
  if (authStore.isAuthenticated) {
    await load();
  }
});
</script>

<template>
  <div class="w-full max-w-6xl mx-auto py-2 text-ink">
    <section
      v-if="!authStore.initialized"
      class="ms-card p-6 text-center mx-auto my-4 max-w-lg"
    >
      <div class="ms-spinner text-accent mb-3 w-7 h-7" role="status"></div>
      <p class="text-ink-muted mb-0">Loading session...</p>
    </section>

    <section
      v-else-if="!authStore.isAuthenticated"
      class="ms-card p-4 md:p-6 text-center mx-auto my-4 max-w-xl"
    >
      <div class="mb-3 flex justify-center text-accent">
        <Trophy :size="48" aria-hidden="true" />
      </div>
      <h1 class="text-2xl font-bold mb-2">Weekly Leagues</h1>
      <p class="text-ink-muted mb-4">
        Run recurring trivia nights with persistent season standings, team or solo rosters,
        regular-player badges, and co-host management. Sign in with Logto to create or manage your
        leagues.
      </p>
      <button
        type="button"
        class="ms-btn ms-btn-lg ms-btn-accent px-4"
        @click="authStore.login('/leagues')"
      >
        <LogIn :size="18" aria-hidden="true" />
        <span>Sign In with Logto</span>
      </button>
    </section>

    <template v-else>
      <div class="flex flex-wrap items-center justify-between gap-3 mb-4">
        <div>
          <h1 class="text-2xl font-bold mb-1">Weekly Leagues</h1>
          <p class="text-ink-muted text-sm mb-0">Recurring trivia series with persistent standings, rosters, and co-hosts.</p>
        </div>
        <button type="button" class="ms-btn ms-btn-accent" @click="showCreate = !showCreate">
          {{ showCreate ? 'Cancel' : 'Create League' }}
        </button>
      </div>

      <div v-if="error" class="ms-alert ms-alert-danger text-sm mb-4">{{ error }}</div>

    <form v-if="showCreate" class="ms-card border-accent p-4 mb-4 text-ink" @submit.prevent="createLeague">
      <h2 class="text-base font-semibold text-ink mb-3">New Weekly League</h2>
      <div class="grid grid-cols-1 md:grid-cols-12 gap-2 items-end">
        <div class="md:col-span-6">
          <label class="block text-xs font-medium text-ink mb-1" for="new-league-name">League Name</label>
          <input
            id="new-league-name"
            v-model="newName"
            type="text"
            maxlength="80"
            class="ms-input ms-input-sm"
            placeholder="Taproom Tuesday Trivia"
            required
          />
        </div>
        <div class="md:col-span-4">
          <label class="block text-xs font-medium text-ink mb-1" for="new-league-format">Format</label>
          <select
            id="new-league-format"
            v-model.number="newFormat"
            class="ms-select ms-select-sm"
          >
            <option :value="CompetitionFormat.Solo">Solo League</option>
            <option :value="CompetitionFormat.Teams">Team League</option>
          </select>
        </div>
        <div class="md:col-span-2">
          <button type="submit" class="ms-btn ms-btn-sm ms-btn-accent w-full" :disabled="creating">
            {{ creating ? 'Creating…' : 'Create' }}
          </button>
        </div>
      </div>
    </form>

    <div v-if="loading" class="text-ink-muted">Loading leagues…</div>
    <div v-else-if="leagues.length === 0" class="ms-card p-4 text-center text-ink-muted">
      No leagues yet. Create one to get started.
    </div>
    <div v-else class="grid grid-cols-1 md:grid-cols-2 lg:grid-cols-3 gap-3">
      <div v-for="league in leagues" :key="league.leagueId" class="ms-card h-full flex flex-col p-3.5 text-ink">
        <div class="flex justify-between items-start gap-2 mb-2">
          <h2 class="text-lg font-semibold mb-0">{{ league.name }}</h2>
          <span class="ms-badge ms-badge-muted">
            {{ league.settings.competitionFormat === CompetitionFormat.Teams ? 'Team' : 'Solo' }}
          </span>
        </div>
        <div class="text-xs text-ink-muted mb-3">/{{ league.slug }}</div>
        <div class="flex gap-2 mt-auto">
          <RouterLink :to="`/leagues/${league.slug}`" class="ms-btn ms-btn-sm ms-btn-outline-light flex-1">
            Open
          </RouterLink>
          <RouterLink
            v-if="league.currentUserRole === LeagueMemberRole.Admin"
            :to="`/leagues/${league.slug}/manage`"
            class="ms-btn ms-btn-sm ms-btn-outline-accent"
          >
            Manage
          </RouterLink>
        </div>
      </div>
    </div>
    </template>
  </div>
</template>
