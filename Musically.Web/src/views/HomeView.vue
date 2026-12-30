<script setup lang="ts">
import { ArrowRight, IdCard, PlayCircle, Radio, Trophy } from '@lucide/vue';
import { computed, onMounted, ref, shallowRef } from 'vue';
import { RouterLink, useRouter } from 'vue-router';
import { normalizeRoomCode } from '@/utils/sessionStorage';

interface HealthResponse {
  status: string;
  service: string;
  database: string;
  timestampUtc: string;
}

const router = useRouter();
const roomCodeInput = shallowRef('');
const joinError = shallowRef<string | null>(null);

const healthLoading = shallowRef(true);
const health = ref<HealthResponse | null>(null);
const healthError = shallowRef<string | null>(null);

const healthTextClass = computed(() => {
  if (healthLoading.value) {
    return 'text-ink-muted';
  }
  if (healthError.value || !health.value) {
    return 'text-danger';
  }
  return health.value.status.toLowerCase() === 'ok' ? 'text-success' : 'text-accent';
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
  <div class="my-auto mx-auto w-full max-w-4xl">
    <div class="text-center mb-5">
      <div class="text-xs uppercase tracking-wider text-accent font-semibold mb-2">
        Live Host-Led Musical Trivia
      </div>
      <h1 class="text-3xl sm:text-4xl font-bold text-ink tracking-tight mb-2">
        Guess the Track Before the Board Fills
      </h1>
      <p class="text-ink-muted mx-auto mb-0 max-w-xl text-sm sm:text-base">
        One host plays the music out loud while everyone joins on their phone, races the letter
        reveal board, and climbs the live leaderboard.
      </p>
    </div>

    <div class="grid grid-cols-1 lg:grid-cols-12 gap-3 items-stretch">
      <div class="lg:col-span-7">
        <section class="ms-card p-5 h-full flex flex-col justify-between">
          <div>
            <h2 class="text-xl font-bold text-ink mb-1">Quick Join a Room</h2>
            <p class="text-ink-muted text-sm mb-4">
              Jump straight in as a guest with no sign-up required, or sign in anytime to save
              lifetime stats.
            </p>

            <form class="flex flex-col gap-3" @submit.prevent="handleQuickJoin">
              <div>
                <label
                  for="quickJoinRoomCode"
                  class="block text-xs uppercase tracking-wider text-ink-muted font-semibold mb-1.5"
                >
                  Room Code
                </label>
                <div class="flex items-stretch">
                  <input
                    id="quickJoinRoomCode"
                    v-model="roomCodeInput"
                    type="text"
                    maxlength="12"
                    autocomplete="off"
                    autocapitalize="characters"
                    placeholder="e.g. ABCD"
                    class="ms-input ms-input-lg ms-room-code uppercase rounded-r-none border-r-0 flex-1 min-w-0"
                    @input="joinError = null"
                  />
                  <button
                    type="submit"
                    class="ms-btn ms-btn-lg ms-btn-accent rounded-l-none px-5 shrink-0"
                  >
                    <span>Join</span>
                    <ArrowRight :size="18" aria-hidden="true" />
                  </button>
                </div>
                <div v-if="joinError" class="text-danger text-sm mt-2">{{ joinError }}</div>
              </div>
            </form>
          </div>

          <div
            class="mt-4 pt-3 border-t border-white/10 flex justify-between items-center flex-wrap gap-2"
          >
            <RouterLink to="/play" class="ms-btn ms-btn-sm ms-btn-ghost">
              Open Full Player Lobby
            </RouterLink>
            <button
              type="button"
              class="bg-transparent border-0 p-0 text-xs font-medium cursor-pointer hover:underline"
              :class="healthTextClass"
              title="Click to re-check /api/health"
              @click="checkHealth"
            >
              {{ healthLabel }}
            </button>
          </div>
        </section>
      </div>

      <div class="lg:col-span-5 flex flex-col gap-3">
        <section class="ms-card p-4 flex-1 flex flex-col justify-between">
          <div>
            <h2 class="text-lg font-bold text-ink mb-1 flex items-center gap-2">
              <Radio :size="18" class="text-info shrink-0" aria-hidden="true" />
              <span>Host a Room</span>
            </h2>
            <p class="text-ink-muted text-sm mb-4">
              Plug into speakers, control round pacing, view live solve telemetry, and generate a
              scannable QR join code.
            </p>
          </div>
          <RouterLink to="/host" class="ms-btn ms-btn-primary w-full">
            <PlayCircle :size="17" aria-hidden="true" />
            <span>Go to Host Console</span>
          </RouterLink>
        </section>

        <section class="ms-card p-4 flex-1 flex flex-col justify-between">
          <div>
            <h2 class="text-lg font-bold text-ink mb-1 flex items-center gap-2">
              <Trophy :size="18" class="text-accent shrink-0" aria-hidden="true" />
              <span>Player Profile &amp; Stats</span>
            </h2>
            <p class="text-ink-muted text-sm mb-4">
              View lifetime rounds solved, average speed, edit your display name, or claim recent
              guest games.
            </p>
          </div>
          <RouterLink to="/profile" class="ms-btn ms-btn-outline-accent w-full">
            <IdCard :size="17" aria-hidden="true" />
            <span>Open Profile</span>
          </RouterLink>
        </section>
      </div>
    </div>
  </div>
</template>
