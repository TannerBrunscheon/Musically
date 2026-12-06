<script setup lang="ts">
import { computed, onMounted, ref } from 'vue';
import { RouterLink, useRouter } from 'vue-router';
import { normalizeRoomCode } from '@/utils/sessionStorage';

interface HealthResponse {
  status: string;
  service: string;
  database: string;
  timestampUtc: string;
}

const router = useRouter();
const roomCodeInput = ref('');
const joinError = ref<string | null>(null);

const healthLoading = ref(true);
const health = ref<HealthResponse | null>(null);
const healthError = ref<string | null>(null);

const healthBadgeClass = computed(() => {
  if (healthLoading.value) {
    return 'text-bg-secondary';
  }
  if (healthError.value || !health.value) {
    return 'text-bg-danger';
  }
  return health.value.status.toLowerCase() === 'ok' ? 'text-bg-success' : 'text-bg-warning text-dark';
});

const healthLabel = computed(() => {
  if (healthLoading.value) {
    return 'API: checking...';
  }
  if (healthError.value || !health.value) {
    return 'API: offline';
  }
  return `API: ${health.value.status} (${health.value.database})`;
});

async function checkHealth(): Promise<void> {
  healthLoading.value = true;
  healthError.value = null;

  try {
    const response = await fetch('/api/health');
    const payload = (await response.json()) as HealthResponse;
    health.value = payload;
    if (!response.ok) {
      healthError.value = `HTTP ${response.status}`;
    }
  } catch (err) {
    healthError.value = err instanceof Error ? err.message : 'Unavailable';
  } finally {
    healthLoading.value = false;
  }
}

function handleQuickJoin(): void {
  const normalized = normalizeRoomCode(roomCodeInput.value);
  if (!normalized) {
    joinError.value = 'Enter a room code to join.';
    return;
  }
  joinError.value = null;
  void router.push({ name: 'play', params: { roomCode: normalized } });
}

onMounted(() => {
  void checkHealth();
});
</script>

<template>
  <div class="my-auto mx-auto w-100" style="max-width: 56rem">
    <div class="text-center mb-4">
      <span class="badge rounded-pill text-bg-dark border border-warning-subtle text-warning px-3 py-2 mb-3">
        <i class="bi bi-soundwave me-1"></i>Live Host-Led Musical Trivia
      </span>
      <h1 class="display-5 fw-bold mb-2">Guess the Track Before the Board Fills</h1>
      <p class="text-secondary mx-auto mb-0" style="max-width: 38rem">
        One host plays the music out loud while everyone joins on their phone, races the letter
        reveal board, and climbs the live leaderboard.
      </p>
    </div>

    <div class="row g-3 align-items-stretch">
      <div class="col-12 col-lg-7">
        <section class="ms-card p-4 h-100 d-flex flex-column justify-content-between">
          <div>
            <h2 class="h4 fw-bold mb-1">
              <i class="bi bi-lightning-charge-fill text-warning me-2"></i>Quick Join a Room
            </h2>
            <p class="text-secondary small mb-3">
              Jump straight in as a guest with no sign-up required, or sign in anytime to save
              lifetime stats.
            </p>

            <form class="d-flex flex-column gap-3" @submit.prevent="handleQuickJoin">
              <div>
                <label for="quickJoinRoomCode" class="form-label small text-uppercase text-secondary fw-semibold">
                  Room Code
                </label>
                <div class="input-group input-group-lg">
                  <input
                    id="quickJoinRoomCode"
                    v-model="roomCodeInput"
                    type="text"
                    maxlength="12"
                    autocomplete="off"
                    autocapitalize="characters"
                    placeholder="e.g. ABCD"
                    class="form-control bg-dark text-light border-secondary ms-room-code text-uppercase"
                    @input="joinError = null"
                  />
                  <button type="submit" class="btn btn-warning fw-bold text-dark px-4">
                    Join <i class="bi bi-arrow-right ms-1"></i>
                  </button>
                </div>
                <div v-if="joinError" class="text-danger small mt-2">{{ joinError }}</div>
              </div>
            </form>
          </div>

          <div class="mt-4 pt-3 border-top border-secondary-subtle d-flex justify-content-between align-items-center flex-wrap gap-2">
            <RouterLink to="/play" class="btn btn-sm btn-outline-light">
              <i class="bi bi-controller me-1"></i>Open Full Player Lobby
            </RouterLink>
            <button
              type="button"
              class="badge border-0 py-2 px-3"
              :class="healthBadgeClass"
              title="Click to re-check /api/health"
              @click="checkHealth"
            >
              <i class="bi bi-activity me-1"></i>{{ healthLabel }}
            </button>
          </div>
        </section>
      </div>

      <div class="col-12 col-lg-5 d-flex flex-column gap-3">
        <section class="ms-card p-4 flex-grow-1 d-flex flex-column justify-content-between">
          <div>
            <h2 class="h5 fw-bold mb-1">
              <i class="bi bi-broadcast text-info me-2"></i>Host a Room
            </h2>
            <p class="text-secondary small mb-3">
              Plug into speakers, control round pacing, view live solve telemetry, and generate a
              scannable QR join code.
            </p>
          </div>
          <RouterLink to="/host" class="btn btn-primary fw-semibold w-100">
            <i class="bi bi-play-circle me-2"></i>Go to Host Console
          </RouterLink>
        </section>

        <section class="ms-card p-4 flex-grow-1 d-flex flex-column justify-content-between">
          <div>
            <h2 class="h5 fw-bold mb-1">
              <i class="bi bi-trophy text-warning me-2"></i>Player Profile & Stats
            </h2>
            <p class="text-secondary small mb-3">
              View lifetime rounds solved, average speed, edit your display name, or claim recent
              guest games.
            </p>
          </div>
          <RouterLink to="/profile" class="btn btn-outline-warning fw-semibold w-100">
            <i class="bi bi-person-badge me-2"></i>Open Profile
          </RouterLink>
        </section>
      </div>
    </div>
  </div>
</template>
