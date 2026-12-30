<script setup lang="ts">
import {
  AlertTriangle,
  BarChart3,
  CheckCircle2,
  CloudUpload,
  IdCard,
  Link,
  LogIn,
  RefreshCw,
  Trophy,
} from '@lucide/vue';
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
      class="ms-card p-4 md:p-6 text-center mx-auto my-4 max-w-xl"
    >
      <div class="mb-3 flex justify-center text-accent">
        <IdCard :size="48" aria-hidden="true" />
      </div>
      <h1 class="text-2xl font-bold mb-2">Sign In to View Your Profile</h1>
      <p class="text-ink-muted mb-4">
        Sign in with Logto to customize your display name, track lifetime trivia stats, and claim
        any games you played as a guest on this device.
      </p>
      <button
        type="button"
        class="ms-btn ms-btn-lg ms-btn-accent px-4"
        @click="authStore.login('/profile')"
      >
        <LogIn :size="18" aria-hidden="true" />
        <span>Sign In with Logto</span>
      </button>
    </section>

    <!-- Authenticated Profile -->
    <div v-else class="flex flex-col gap-4">
      <section class="ms-card p-4">
        <div class="flex justify-between items-center flex-wrap gap-3 mb-4">
          <div class="flex items-center gap-3">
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
              class="rounded-full bg-accent text-canvas font-bold inline-flex items-center justify-center w-14 h-14 text-xl"
            >
              {{ (authStore.displayName || 'P').charAt(0).toUpperCase() }}
            </div>

            <div>
              <h1 class="text-xl font-bold mb-0 flex items-center gap-2">
                <span>{{ authStore.displayName }}</span>
                <span v-if="authStore.isAdmin" class="ms-badge ms-badge-accent">Admin</span>
              </h1>
              <div class="text-ink-muted text-xs">
                {{ authStore.profile?.email || 'Authenticated via Logto' }}
              </div>
            </div>
          </div>

          <button
            type="button"
            class="ms-btn ms-btn-sm ms-btn-outline-light"
            :disabled="loadingData"
            @click="loadProfileAndStats"
          >
            <RefreshCw :size="14" aria-hidden="true" />
            <span>Refresh</span>
          </button>
        </div>

        <form class="grid grid-cols-1 sm:grid-cols-12 gap-2 items-end" @submit.prevent="handleSaveDisplayName">
          <div class="sm:col-span-8">
            <label for="profileDisplayName" class="block text-xs text-ink-muted font-semibold mb-1">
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

      <!-- Lifetime Stats Grid -->
      <section class="ms-card p-4">
        <h2 class="text-lg font-bold mb-3 flex items-center gap-2">
          <BarChart3 :size="19" class="text-accent" aria-hidden="true" />
          <span>Lifetime Stats</span>
        </h2>

        <div class="grid grid-cols-2 md:grid-cols-3 gap-3">
          <div class="ms-subcard p-3 text-center h-full">
            <div class="text-xs text-ink-muted mb-1">Rounds Solved</div>
            <div class="text-3xl font-bold text-info">{{ authStore.stats?.roundsSolved ?? 0 }}</div>
          </div>
          <div class="ms-subcard p-3 text-center h-full">
            <div class="text-xs text-ink-muted mb-1">Match Wins</div>
            <div class="text-3xl font-bold text-accent">{{ authStore.stats?.matchWins ?? 0 }}</div>
          </div>
          <div class="ms-subcard p-3 text-center h-full">
            <div class="text-xs text-ink-muted mb-1">1st-Place Finishes</div>
            <div class="text-3xl font-bold text-accent">{{ authStore.stats?.firstPlaceFinishes ?? 0 }}</div>
          </div>
          <div class="ms-subcard p-3 text-center h-full">
            <div class="text-xs text-ink-muted mb-1">Avg Solve Speed</div>
            <div class="text-3xl font-bold text-success">{{ formattedAverageSolve }}</div>
          </div>
          <div class="ms-subcard p-3 text-center h-full">
            <div class="text-xs text-ink-muted mb-1">Avg Pts / Guessed Song</div>
            <div class="text-3xl font-bold text-info">{{ formattedAvgPointsPerSong }}</div>
          </div>
          <div class="ms-subcard p-3 text-center h-full">
            <div class="text-xs text-ink-muted mb-1">Games Played</div>
            <div class="text-3xl font-bold">{{ authStore.stats?.gamesPlayed ?? 0 }}</div>
          </div>
          <div class="col-span-2 md:col-span-3">
            <div class="ms-subcard py-2 px-3 flex justify-between items-center">
              <span class="text-xs text-ink-muted">Total Points (All-Time)</span>
              <span class="font-bold text-ink">
                {{ (authStore.stats?.totalPoints ?? 0).toLocaleString() }}
              </span>
            </div>
          </div>
        </div>
      </section>

      <!-- Season Trophies -->
      <section v-if="seasonTrophies.length > 0" class="ms-card p-4">
        <h2 class="text-lg font-bold mb-3 flex items-center gap-2">
          <Trophy :size="19" class="text-accent" aria-hidden="true" />
          <span>Season Trophies</span>
        </h2>
        <div class="grid grid-cols-1 md:grid-cols-2 gap-3">
          <div v-for="trophy in seasonTrophies" :key="`${trophy.seasonId}-${trophy.entityId}`">
            <div class="ms-subcard p-3 h-full flex flex-col gap-1">
              <div class="flex justify-between items-center gap-2">
                <span class="ms-badge ms-badge-accent">Season Champion</span>
                <span class="text-xs text-ink-muted">
                  {{ new Date(trophy.awardedAtUtc).toLocaleDateString() }}
                </span>
              </div>
              <div class="font-semibold text-accent mt-1">
                {{ trophy.leagueName }} — {{ trophy.seasonName }}
              </div>
              <div class="text-xs text-ink">
                {{ trophy.entityName }} · {{ trophy.finalPoints.toLocaleString() }} pts
              </div>
            </div>
          </div>
        </div>
      </section>

      <!-- Claim Guest Game History -->
      <section class="ms-card p-4">
        <div class="flex justify-between items-center flex-wrap gap-3">
          <div>
            <h2 class="text-lg font-bold mb-1 flex items-center gap-2">
              <CloudUpload :size="19" class="text-info" aria-hidden="true" />
              <span>Claim Guest Game History</span>
            </h2>
            <p class="text-ink-muted text-xs mb-0">
              Links unclaimed guest rounds played from this browser session
              (<code class="text-accent font-mono">{{ maskedSessionId }}</code>) to your account.
            </p>
          </div>

          <button
            type="button"
            class="ms-btn ms-btn-accent"
            :disabled="claiming"
            @click="handleClaimGuestHistory"
          >
            <span v-if="claiming" class="ms-spinner w-4 h-4"></span>
            <Link v-else :size="16" aria-hidden="true" />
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
