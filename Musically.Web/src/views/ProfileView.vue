<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue';
import { seasonsApi } from '@/services/seasonsApi';
import { useAuthStore } from '@/stores/useAuthStore';
import type { ProfileSeasonTrophyDto } from '@/types/seasons';
import { getOrCreatePlayerSessionId, HttpError } from '@/utils/sessionStorage';

const authStore = useAuthStore();
const playerSessionId = getOrCreatePlayerSessionId();

const displayNameInput = ref('');
const savingName = ref(false);
const nameSuccessMessage = ref<string | null>(null);
const nameErrorMessage = ref<string | null>(null);

const claiming = ref(false);
const claimSuccessMessage = ref<string | null>(null);
const claimErrorMessage = ref<string | null>(null);
const loadingData = ref(false);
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
  <div class="mx-auto w-100" style="max-width: 52rem">
    <!-- Loading -->
    <section
      v-if="!authStore.initialized"
      class="ms-card p-5 text-center mx-auto my-4"
      style="max-width: 34rem"
    >
      <div class="spinner-border text-warning mb-3" role="status"></div>
      <p class="text-secondary mb-0">Loading session...</p>
    </section>

    <!-- Sign-In Gate -->
    <section
      v-else-if="!authStore.isAuthenticated"
      class="ms-card p-4 p-md-5 text-center mx-auto my-4"
      style="max-width: 36rem"
    >
      <div class="mb-3">
        <i class="bi bi-person-badge display-4 text-warning"></i>
      </div>
      <h1 class="h3 fw-bold mb-2">Sign In to View Your Profile</h1>
      <p class="text-secondary mb-4">
        Sign in with Logto to customize your display name, track lifetime trivia stats, and claim
        any games you played as a guest on this device.
      </p>
      <button
        type="button"
        class="btn btn-warning btn-lg fw-bold text-dark px-4"
        @click="authStore.login('/profile')"
      >
        <i class="bi bi-box-arrow-in-right me-2"></i>Sign In with Logto
      </button>
    </section>

    <!-- Authenticated Profile -->
    <div v-else class="d-flex flex-column gap-4">
      <section class="ms-card p-4">
        <div class="d-flex justify-content-between align-items-center flex-wrap gap-3 mb-4">
          <div class="d-flex align-items-center gap-3">
            <img
              v-if="authStore.profile?.avatarUrl || authStore.user?.avatarUrl"
              :src="authStore.profile?.avatarUrl || authStore.user?.avatarUrl || ''"
              alt="Profile avatar"
              width="56"
              height="56"
              class="rounded-circle border border-secondary object-fit-cover"
            />
            <div
              v-else
              class="rounded-circle bg-warning text-dark fw-bold d-inline-flex align-items-center justify-content-center"
              style="width: 56px; height: 56px; font-size: 1.35rem"
            >
              {{ (authStore.displayName || 'P').charAt(0).toUpperCase() }}
            </div>

            <div>
              <h1 class="h4 fw-bold mb-0 d-flex align-items-center gap-2">
                <span>{{ authStore.displayName }}</span>
                <span v-if="authStore.isAdmin" class="badge text-bg-warning text-dark">Admin</span>
              </h1>
              <div class="text-secondary small">
                {{ authStore.profile?.email || 'Authenticated via Logto' }}
              </div>
            </div>
          </div>

          <button
            type="button"
            class="btn btn-sm btn-outline-light"
            :disabled="loadingData"
            @click="loadProfileAndStats"
          >
            <i class="bi bi-arrow-clockwise me-1"></i>Refresh
          </button>
        </div>

        <form class="row g-2 align-items-end" @submit.prevent="handleSaveDisplayName">
          <div class="col-12 col-sm-8">
            <label for="profileDisplayName" class="form-label small text-secondary fw-semibold">
              Display Name (1–40 chars)
            </label>
            <input
              id="profileDisplayName"
              v-model="displayNameInput"
              type="text"
              maxlength="40"
              required
              class="form-control bg-dark text-light border-secondary"
            />
          </div>
          <div class="col-12 col-sm-4">
            <button
              type="submit"
              class="btn btn-primary fw-semibold w-100"
              :disabled="savingName"
            >
              <span v-if="savingName" class="spinner-border spinner-border-sm me-1"></span>
              Save Name
            </button>
          </div>
        </form>

        <div v-if="nameSuccessMessage" class="alert alert-success py-2 small mt-3 mb-0">
          {{ nameSuccessMessage }}
        </div>
        <div v-if="nameErrorMessage" class="alert alert-danger py-2 small mt-3 mb-0">
          {{ nameErrorMessage }}
        </div>
      </section>

      <!-- Lifetime Stats Grid -->
      <section class="ms-card p-4">
        <h2 class="h5 fw-bold mb-3">
          <i class="bi bi-bar-chart-fill text-warning me-2"></i>Lifetime Stats
        </h2>

        <div class="row g-3">
          <div class="col-6 col-md-4">
            <div class="ms-subcard p-3 text-center h-100">
              <div class="small text-secondary mb-1">Rounds Solved</div>
              <div class="fs-3 fw-bold text-info">{{ authStore.stats?.roundsSolved ?? 0 }}</div>
            </div>
          </div>
          <div class="col-6 col-md-4">
            <div class="ms-subcard p-3 text-center h-100">
              <div class="small text-secondary mb-1">Match Wins</div>
              <div class="fs-3 fw-bold text-warning">{{ authStore.stats?.matchWins ?? 0 }}</div>
            </div>
          </div>
          <div class="col-6 col-md-4">
            <div class="ms-subcard p-3 text-center h-100">
              <div class="small text-secondary mb-1">1st-Place Finishes</div>
              <div class="fs-3 fw-bold text-warning">{{ authStore.stats?.firstPlaceFinishes ?? 0 }}</div>
            </div>
          </div>
          <div class="col-6 col-md-4">
            <div class="ms-subcard p-3 text-center h-100">
              <div class="small text-secondary mb-1">Avg Solve Speed</div>
              <div class="fs-3 fw-bold text-success">{{ formattedAverageSolve }}</div>
            </div>
          </div>
          <div class="col-6 col-md-4">
            <div class="ms-subcard p-3 text-center h-100">
              <div class="small text-secondary mb-1">Avg Pts / Guessed Song</div>
              <div class="fs-3 fw-bold text-info">{{ formattedAvgPointsPerSong }}</div>
            </div>
          </div>
          <div class="col-6 col-md-4">
            <div class="ms-subcard p-3 text-center h-100">
              <div class="small text-secondary mb-1">Games Played</div>
              <div class="fs-3 fw-bold">{{ authStore.stats?.gamesPlayed ?? 0 }}</div>
            </div>
          </div>
          <div class="col-12">
            <div class="ms-subcard p-2 px-3 d-flex justify-content-between align-items-center">
              <span class="small text-secondary">Total Points (All-Time)</span>
              <span class="fw-bold text-light">
                {{ (authStore.stats?.totalPoints ?? 0).toLocaleString() }}
              </span>
            </div>
          </div>
        </div>
      </section>

      <!-- Season Trophies -->
      <section v-if="seasonTrophies.length > 0" class="ms-card p-4">
        <h2 class="h5 fw-bold mb-3">
          <i class="bi bi-trophy-fill text-warning me-2"></i>Season Trophies
        </h2>
        <div class="row g-3">
          <div v-for="trophy in seasonTrophies" :key="`${trophy.seasonId}-${trophy.entityId}`" class="col-md-6">
            <div class="ms-subcard p-3 h-100 d-flex flex-column gap-1">
              <div class="d-flex justify-content-between align-items-center gap-2">
                <span class="badge bg-warning text-dark">Season Champion</span>
                <span class="small text-light opacity-75">
                  {{ new Date(trophy.awardedAtUtc).toLocaleDateString() }}
                </span>
              </div>
              <div class="fw-semibold text-warning mt-1">
                {{ trophy.leagueName }} — {{ trophy.seasonName }}
              </div>
              <div class="small text-light">
                {{ trophy.entityName }} · {{ trophy.finalPoints.toLocaleString() }} pts
              </div>
            </div>
          </div>
        </div>
      </section>

      <!-- Claim Guest Game History -->
      <section class="ms-card p-4">
        <div class="d-flex justify-content-between align-items-center flex-wrap gap-3">
          <div>
            <h2 class="h5 fw-bold mb-1">
              <i class="bi bi-cloud-arrow-up-fill text-info me-2"></i>Claim Guest Game History
            </h2>
            <p class="text-secondary small mb-0">
              Links unclaimed guest rounds played from this browser session
              (<code>{{ maskedSessionId }}</code>) to your account.
            </p>
          </div>

          <button
            type="button"
            class="btn btn-warning fw-bold text-dark"
            :disabled="claiming"
            @click="handleClaimGuestHistory"
          >
            <span v-if="claiming" class="spinner-border spinner-border-sm me-2"></span>
            <i v-else class="bi bi-link-45deg me-1"></i>Claim Guest Game History
          </button>
        </div>

        <div v-if="claimSuccessMessage" class="alert alert-success py-2 small mt-3 mb-0">
          <i class="bi bi-check-circle-fill me-2"></i>{{ claimSuccessMessage }}
        </div>
        <div v-if="claimErrorMessage" class="alert alert-warning py-2 small mt-3 mb-0">
          <i class="bi bi-exclamation-triangle-fill me-2"></i>{{ claimErrorMessage }}
        </div>
      </section>
    </div>
  </div>
</template>
