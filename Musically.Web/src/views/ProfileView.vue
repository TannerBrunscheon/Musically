<script setup lang="ts">
import { AlertTriangle, CheckCircle2 } from '@lucide/vue';
import { computed, onMounted, ref, shallowRef, watch } from 'vue';
import { seasonsApi } from '@/services/seasonsApi';
import { useAuthStore } from '@/stores/useAuthStore';
import type { ProfileSeasonTrophyDto } from '@/types/seasons';
import { getOrCreatePlayerSessionId, HttpError } from '@/utils/sessionStorage';

const authStore = useAuthStore();
const playerSessionId = getOrCreatePlayerSessionId();

const displayNameInput = shallowRef('');
const savingName = shallowRef(false);
const nameSuccessMessage = shallowRef<string | null>(null);
const nameErrorMessage = shallowRef<string | null>(null);

const claiming = shallowRef(false);
const claimSuccessMessage = shallowRef<string | null>(null);
const claimErrorMessage = shallowRef<string | null>(null);
const loadingData = shallowRef(false);
const seasonTrophies = ref<ProfileSeasonTrophyDto[]>([]);
let autoClaimAttempted = false;

const formattedAverageSolve = computed(() => {
  const stats = authStore.stats;
  if (!stats || stats.roundsSolved === 0 || stats.averageSolveTimeMs <= 0) {
    return '—';
  }
  return `${(stats.averageSolveTimeMs / 1000).toFixed(1)}s`;
});

const formattedAvgPointsPerSong = computed(() => {
  const stats = authStore.stats;
  if (!stats || stats.roundsSolved === 0) {
    return '—';
  }
  const value = stats.avgPointsPerGuessedSong ?? 0;
  return value.toLocaleString();
});

const maskedSessionId = computed(() => {
  if (playerSessionId.length < 12) {
    return playerSessionId;
  }
  return `${playerSessionId.slice(0, 8)}...${playerSessionId.slice(-4)}`;
});

async function tryAutoClaimGuestHistory(): Promise<void> {
  if (autoClaimAttempted || !authStore.isAuthenticated || !playerSessionId) {
    return;
  }
  autoClaimAttempted = true;
  try {
    const result = await authStore.claimGuest(playerSessionId, false);
    if (result.claimedRooms > 0 || result.claimedRoundResults > 0) {
      claimSuccessMessage.value = `Automatically linked ${result.claimedRooms} room(s) and ${result.claimedRoundResults} round result(s) from this device.`;
      await authStore.fetchStats();
    }
  } catch {
    // Silent best-effort auto-claim; user can always click the manual button.
  }
}

async function loadProfileAndStats(): Promise<void> {
  if (!authStore.isAuthenticated) {
    return;
  }
  loadingData.value = true;
  try {
    const [profile, , trophies] = await Promise.all([
      authStore.fetchProfile(),
      authStore.fetchStats(),
      seasonsApi.getMyTrophies().catch(() => [] as ProfileSeasonTrophyDto[]),
    ]);
    displayNameInput.value = profile.displayName;
    seasonTrophies.value = trophies;
    await tryAutoClaimGuestHistory();
  } catch (err) {
    nameErrorMessage.value = err instanceof Error ? err.message : 'Unable to load profile.';
  } finally {
    loadingData.value = false;
  }
}

async function handleSaveDisplayName(): Promise<void> {
  const trimmed = displayNameInput.value.trim();
  if (trimmed.length < 1 || trimmed.length > 40) {
    nameErrorMessage.value = 'Display name must be between 1 and 40 characters.';
    return;
  }

  savingName.value = true;
  nameSuccessMessage.value = null;
  nameErrorMessage.value = null;

  try {
    const updated = await authStore.updateProfile(trimmed);
    displayNameInput.value = updated.displayName;
    nameSuccessMessage.value = 'Display name updated.';
  } catch (err) {
    nameErrorMessage.value = err instanceof Error ? err.message : 'Failed to update display name.';
  } finally {
    savingName.value = false;
  }
}

async function handleClaimGuestHistory(): Promise<void> {
  claiming.value = true;
  claimSuccessMessage.value = null;
  claimErrorMessage.value = null;

  try {
    const result = await authStore.claimGuest(playerSessionId);
    claimSuccessMessage.value = `Claimed ${result.claimedRooms} room(s) and ${result.claimedRoundResults} round result(s).`;
    await authStore.fetchStats();
  } catch (err) {
    if (err instanceof HttpError && err.status === 429) {
      claimErrorMessage.value = 'Too many claim attempts. Please wait a minute and try again.';
    } else {
      claimErrorMessage.value =
        err instanceof Error ? err.message : 'Unable to claim guest game history.';
    }
  } finally {
    claiming.value = false;
  }
}

watch(
  () => [authStore.initialized, authStore.isAuthenticated],
  ([initialized, authenticated]) => {
    if (initialized && authenticated) {
      void loadProfileAndStats();
    }
  },
  { immediate: true },
);

onMounted(() => {
  if (!authStore.initialized) {
    void authStore.fetchMe();
  }
});
</script>

<template>
  <div class="mx-auto w-full max-w-[52rem]">
    <!-- Loading -->
    <section
      v-if="!authStore.initialized"
      class="ms-card p-6 text-center mx-auto my-4 max-w-lg"
    >
      <div class="ms-spinner text-accent mb-3 w-7 h-7" role="status"></div>
      <p class="text-ink-muted mb-0">Loading session...</p>
    </section>

    <!-- Sign-In Gate -->
    <section
      v-else-if="!authStore.isAuthenticated"
      class="mx-auto my-8 sm:my-12 max-w-xl w-full py-4"
    >
      <h1 class="cp-poster text-4xl sm:text-5xl text-white mb-3">Sign In to View Your Profile</h1>
      <p class="text-ink-muted text-base leading-relaxed mb-6">
        Customize your display name, track your lifetime stats, and claim guest games played on this
        device.
      </p>
      <button
        type="button"
        class="cp-btn-accent cp-poster text-xl sm:text-2xl tracking-wider px-7 py-3"
        @click="authStore.login('/profile')"
      >
        Sign In
      </button>
    </section>

    <!-- Authenticated Profile -->
    <div v-else class="flex flex-col gap-6 py-2">
      <section>
        <div class="flex justify-between items-center flex-wrap gap-3 mb-5">
          <div class="flex items-center gap-3.5">
            <img
              v-if="authStore.profile?.avatarUrl || authStore.user?.avatarUrl"
              :src="authStore.profile?.avatarUrl || authStore.user?.avatarUrl || ''"
              alt="Profile avatar"
              width="56"
              height="56"
              class="rounded-full border border-white/20 object-cover w-14 h-14"
            />
            <div
              v-else
              class="rounded-full bg-accent text-canvas font-bold inline-flex items-center justify-center w-14 h-14 text-xl cp-poster"
            >
              {{ (authStore.displayName || 'P').charAt(0).toUpperCase() }}
            </div>

            <div>
              <h1 class="cp-poster text-3xl sm:text-4xl text-white mb-0.5 flex items-center gap-2.5">
                <span>{{ authStore.displayName }}</span>
                <span v-if="authStore.isAdmin" class="ms-badge ms-badge-accent font-sans">Admin</span>
              </h1>
              <div class="text-ink-muted text-xs">
                {{ authStore.profile?.email || 'Signed in' }}
              </div>
            </div>
          </div>

          <button
            type="button"
            class="ms-btn ms-btn-sm ms-btn-outline-light"
            :disabled="loadingData"
            @click="loadProfileAndStats"
          >
            Refresh
          </button>
        </div>

        <form class="grid grid-cols-1 sm:grid-cols-12 gap-2.5 items-end max-w-xl" @submit.prevent="handleSaveDisplayName">
          <div class="sm:col-span-8">
            <label for="profileDisplayName" class="block text-xs uppercase tracking-[0.12em] text-ink-muted font-bold mb-1.5">
              Display Name (1–40 chars)
            </label>
            <input
              id="profileDisplayName"
              v-model="displayNameInput"
              type="text"
              maxlength="40"
              required
              class="ms-input"
            />
          </div>
          <div class="sm:col-span-4">
            <button
              type="submit"
              class="ms-btn ms-btn-primary w-full"
              :disabled="savingName"
            >
              <span v-if="savingName" class="ms-spinner w-4 h-4"></span>
              <span>Save Name</span>
            </button>
          </div>
        </form>

        <div v-if="nameSuccessMessage" class="ms-alert ms-alert-success py-2 text-xs mt-3 mb-0">
          {{ nameSuccessMessage }}
        </div>
        <div v-if="nameErrorMessage" class="ms-alert ms-alert-danger py-2 text-xs mt-3 mb-0">
          {{ nameErrorMessage }}
        </div>
      </section>

      <!-- Lifetime Stats Scoreboard -->
      <section class="border-t border-white/10 pt-6">
        <h2 class="cp-poster text-2xl sm:text-3xl text-white mb-4">Lifetime Stats</h2>

        <div class="grid grid-cols-2 sm:grid-cols-3 gap-6 items-end">
          <div class="col-span-2 sm:col-span-1">
            <div class="text-xs uppercase tracking-[0.14em] text-ink-muted font-bold mb-1">
              Match Wins
            </div>
            <div class="cp-mono text-5xl sm:text-6xl font-extrabold text-accent tabular-nums leading-none">
              {{ authStore.stats?.matchWins ?? 0 }}
            </div>
          </div>
          <div>
            <div class="text-xs uppercase tracking-[0.12em] text-ink-muted font-semibold mb-1">
              1st-Place Finishes
            </div>
            <div class="cp-mono text-3xl font-bold text-ink tabular-nums leading-none">
              {{ authStore.stats?.firstPlaceFinishes ?? 0 }}
            </div>
          </div>
          <div>
            <div class="text-xs uppercase tracking-[0.12em] text-ink-muted font-semibold mb-1">
              Games Played
            </div>
            <div class="cp-mono text-3xl font-bold text-ink tabular-nums leading-none">
              {{ authStore.stats?.gamesPlayed ?? 0 }}
            </div>
          </div>
        </div>

        <div class="border-t border-white/10 mt-6 pt-5 grid grid-cols-2 sm:grid-cols-4 gap-5">
          <div>
            <div class="text-xs uppercase tracking-[0.12em] text-ink-muted font-semibold mb-1">
              Total Points
            </div>
            <div class="cp-mono text-xl sm:text-2xl font-bold text-ink tabular-nums">
              {{ (authStore.stats?.totalPoints ?? 0).toLocaleString() }}
            </div>
          </div>
          <div>
            <div class="text-xs uppercase tracking-[0.12em] text-ink-muted font-semibold mb-1">
              Rounds Solved
            </div>
            <div class="cp-mono text-xl sm:text-2xl font-bold text-ink tabular-nums">
              {{ authStore.stats?.roundsSolved ?? 0 }}
            </div>
          </div>
          <div>
            <div class="text-xs uppercase tracking-[0.12em] text-ink-muted font-semibold mb-1">
              Avg Solve Speed
            </div>
            <div class="cp-mono text-xl sm:text-2xl font-bold text-ink tabular-nums">
              {{ formattedAverageSolve }}
            </div>
          </div>
          <div>
            <div class="text-xs uppercase tracking-[0.12em] text-ink-muted font-semibold mb-1">
              Avg Pts / Song
            </div>
            <div class="cp-mono text-xl sm:text-2xl font-bold text-ink tabular-nums">
              {{ formattedAvgPointsPerSong }}
            </div>
          </div>
        </div>
      </section>

      <!-- Season Trophies -->
      <section v-if="seasonTrophies.length > 0" class="border-t border-white/10 pt-6">
        <h2 class="cp-poster text-2xl sm:text-3xl text-white mb-3">Season Trophies</h2>
        <div class="divide-y divide-white/10">
          <div
            v-for="trophy in seasonTrophies"
            :key="`${trophy.seasonId}-${trophy.entityId}`"
            class="py-3 flex flex-wrap justify-between items-center gap-2"
          >
            <div>
              <div class="font-semibold text-white">
                {{ trophy.leagueName }} &middot; {{ trophy.seasonName }}
              </div>
              <div class="text-xs text-ink-muted">
                {{ trophy.entityName }} &middot;
                <span class="cp-mono tabular-nums text-ink">{{ trophy.finalPoints.toLocaleString() }} pts</span>
              </div>
            </div>
            <div class="flex items-center gap-3">
              <span class="ms-badge ms-badge-accent">Season Champion</span>
              <span class="text-xs text-ink-muted cp-mono tabular-nums">
                {{ new Date(trophy.awardedAtUtc).toLocaleDateString() }}
              </span>
            </div>
          </div>
        </div>
      </section>

      <!-- Claim Guest Game History -->
      <section class="border-t border-white/10 pt-6">
        <div class="flex justify-between items-center flex-wrap gap-3">
          <div>
            <h2 class="cp-poster text-2xl text-white mb-1">Claim Guest Game History</h2>
            <p class="text-ink-muted text-xs mb-0">
              Links unclaimed guest rounds played from this browser session
              (<code class="text-accent cp-mono">{{ maskedSessionId }}</code>) to your account.
            </p>
          </div>

          <button
            type="button"
            class="ms-btn ms-btn-accent"
            :disabled="claiming"
            @click="handleClaimGuestHistory"
          >
            <span v-if="claiming" class="ms-spinner w-4 h-4"></span>
            <span>Claim Guest Game History</span>
          </button>
        </div>

        <div v-if="claimSuccessMessage" class="ms-alert ms-alert-success py-2 text-xs mt-3 mb-0 flex items-center gap-2">
          <CheckCircle2 :size="15" class="shrink-0" aria-hidden="true" />
          <span>{{ claimSuccessMessage }}</span>
        </div>
        <div v-if="claimErrorMessage" class="ms-alert ms-alert-warning py-2 text-xs mt-3 mb-0 flex items-center gap-2">
          <AlertTriangle :size="15" class="shrink-0" aria-hidden="true" />
          <span>{{ claimErrorMessage }}</span>
        </div>
      </section>
    </div>
  </div>
</template>
