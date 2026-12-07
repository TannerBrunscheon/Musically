<script setup lang="ts">
import { computed, onMounted, onUnmounted, ref, watch } from 'vue';
import type { PlayerSummaryDto } from '@/types/game';
import {
  buildBottomUpRevealSteps,
  DEFAULT_REVEAL_INTERVAL_MS,
  type RankedPlayerEntry,
} from '@/utils/scoreboardReveal';

const props = withDefaults(
  defineProps<{
    players: PlayerSummaryDto[];
    title?: string;
    emptyText?: string;
    stepIntervalMs?: number;
    immediate?: boolean;
    showDeltaPoints?: boolean;
    showPodiumOnComplete?: boolean;
    highlightDisplayName?: string | null;
  }>(),
  {
    title: 'Standings',
    emptyText: 'No players scored yet.',
    stepIntervalMs: DEFAULT_REVEAL_INTERVAL_MS,
    immediate: false,
    showDeltaPoints: true,
    showPodiumOnComplete: false,
    highlightDisplayName: null,
  },
);

const emit = defineEmits<{
  (e: 'reveal-complete'): void;
}>();

const steps = computed(() => buildBottomUpRevealSteps(props.players));
const revealedStepCount = ref(
  props.immediate ? steps.value.length : Math.min(1, steps.value.length),
);
const activeIntervalMs = ref(props.stepIntervalMs);
const hasEmittedComplete = ref(false);
let revealTimerId: ReturnType<typeof setInterval> | null = null;

const isRevealComplete = computed(
  () => steps.value.length === 0 || revealedStepCount.value >= steps.value.length,
);

const activeStepLabel = computed(() => {
  if (steps.value.length === 0) {
    return '';
  }
  const idx = Math.min(steps.value.length - 1, Math.max(0, revealedStepCount.value - 1));
  return steps.value[idx]?.label ?? '';
});

const revealedRankSet = computed(() => {
  const rankToStep = new Map<number, number>();
  const limit = Math.min(revealedStepCount.value, steps.value.length);
  for (let s = 0; s < limit; s += 1) {
    for (const entry of steps.value[s]!.entries) {
      rankToStep.set(entry.rank, s);
    }
  }
  return rankToStep;
});

const visibleEntries = computed<RankedPlayerEntry[]>(() => {
  const result: RankedPlayerEntry[] = [];
  for (let i = 0; i < props.players.length; i += 1) {
    const rank = i + 1;
    if (revealedRankSet.value.has(rank)) {
      result.push({ rank, player: props.players[i]! });
    }
  }
  return result;
});

const podiumEntries = computed<RankedPlayerEntry[]>(() => {
  if (!props.showPodiumOnComplete || !isRevealComplete.value) {
    return [];
  }
  return props.players.slice(0, 3).map((player, idx) => ({ rank: idx + 1, player }));
});

function clearRevealTimer(): void {
  if (revealTimerId !== null) {
    clearInterval(revealTimerId);
    revealTimerId = null;
  }
}

function emitCompleteOnce(): void {
  if (!hasEmittedComplete.value) {
    hasEmittedComplete.value = true;
    emit('reveal-complete');
  }
}

function revealAll(): void {
  clearRevealTimer();
  revealedStepCount.value = steps.value.length;
  emitCompleteOnce();
}

function startRevealSequence(): void {
  clearRevealTimer();
  hasEmittedComplete.value = false;

  if (steps.value.length === 0 || props.immediate) {
    revealedStepCount.value = steps.value.length;
    emitCompleteOnce();
    return;
  }

  revealedStepCount.value = 1;
  if (steps.value.length <= 1) {
    emitCompleteOnce();
    return;
  }

  const interval = Math.max(300, activeIntervalMs.value);
  revealTimerId = setInterval(() => {
    if (revealedStepCount.value >= steps.value.length) {
      clearRevealTimer();
      emitCompleteOnce();
      return;
    }

    revealedStepCount.value += 1;
    if (revealedStepCount.value >= steps.value.length) {
      clearRevealTimer();
      emitCompleteOnce();
    }
  }, interval);
}

function setPacing(ms: number): void {
  activeIntervalMs.value = ms;
  if (!isRevealComplete.value && !props.immediate) {
    const currentCount = revealedStepCount.value;
    startRevealSequence();
    if (currentCount > revealedStepCount.value) {
      revealedStepCount.value = currentCount;
    }
  }
}

function isFreshEntry(rank: number): boolean {
  if (isRevealComplete.value) {
    return false;
  }
  const latestIdx = revealedStepCount.value - 1;
  return revealedRankSet.value.get(rank) === latestIdx;
}

function isHighlighted(player: PlayerSummaryDto): boolean {
  if (!props.highlightDisplayName) {
    return false;
  }
  return player.displayName.trim().toLowerCase() === props.highlightDisplayName.trim().toLowerCase();
}

function podiumIconColor(rank: number): string {
  if (rank === 1) return 'text-warning';
  if (rank === 2) return 'text-light';
  return 'text-warning-emphasis';
}

watch(
  () => [props.players, props.immediate] as const,
  () => {
    startRevealSequence();
  },
);

onMounted(() => {
  startRevealSequence();
});

onUnmounted(() => {
  clearRevealTimer();
});

defineExpose({
  revealAll,
  revealedStepCount,
  isRevealComplete,
});
</script>

<template>
  <div class="d-flex flex-column gap-3">
    <div class="d-flex justify-content-between align-items-center flex-wrap gap-2">
      <div class="d-flex align-items-center gap-2">
        <h3 class="h6 text-uppercase text-secondary fw-semibold mb-0 ls-1">
          <i class="bi bi-trophy me-2 text-warning"></i>{{ title }}
        </h3>
        <span class="badge text-bg-dark border border-secondary-subtle">
          {{ players.length }} player{{ players.length === 1 ? '' : 's' }}
        </span>
      </div>

      <div v-if="!immediate && players.length > 0" class="d-flex align-items-center gap-2">
        <div v-if="!isRevealComplete" class="btn-group btn-group-sm" role="group" aria-label="Reveal speed">
          <button
            v-for="ms in [1000, 1500, 2000]"
            :key="ms"
            type="button"
            class="btn"
            :class="activeIntervalMs === ms ? 'btn-info text-dark fw-semibold' : 'btn-outline-secondary'"
            @click="setPacing(ms)"
          >
            {{ (ms / 1000).toFixed(ms === 1500 ? 1 : 0) }}s
          </button>
        </div>

        <button
          v-if="!isRevealComplete"
          type="button"
          class="btn btn-sm btn-warning text-dark fw-semibold"
          @click="revealAll"
        >
          <i class="bi bi-lightning-fill me-1"></i>Reveal All
        </button>
        <span v-else class="badge text-bg-success">
          <i class="bi bi-check-lg me-1"></i>Full Board Revealed
        </span>
      </div>
    </div>

    <div
      v-if="!immediate && !isRevealComplete && activeStepLabel"
      class="small text-info d-flex align-items-center gap-2"
    >
      <span class="spinner-grow spinner-grow-sm" aria-hidden="true"></span>
      <span>Revealing {{ activeStepLabel }} (step {{ revealedStepCount }} of {{ steps.length }})</span>
    </div>

    <div v-if="podiumEntries.length > 0" class="row g-2">
      <div
        v-for="entry in podiumEntries"
        :key="entry.player.playerId"
        class="col-12 col-sm-4"
      >
        <div class="ms-podium-card h-100" :class="`ms-podium-card--${entry.rank}`">
          <div class="small text-uppercase fw-semibold mb-1" :class="podiumIconColor(entry.rank)">
            <i class="bi bi-trophy-fill me-1"></i>#{{ entry.rank }} Winner
          </div>
          <div class="fw-bold text-truncate">{{ entry.player.displayName }}</div>
          <div class="fs-5 fw-bold text-warning mt-1">
            {{ entry.player.totalScore.toLocaleString() }} <span class="fs-6 fw-normal">pts</span>
          </div>
        </div>
      </div>
    </div>

    <div v-if="players.length === 0" class="ms-subcard p-3 text-center text-secondary small">
      {{ emptyText }}
    </div>

    <div v-else class="d-flex flex-column gap-2" data-testid="chunked-reveal-list">
      <div
        v-for="entry in visibleEntries"
        :key="entry.player.playerId"
        class="ms-leaderboard-row px-3 py-2 d-flex align-items-center justify-content-between gap-2"
        :class="{
          'ms-leaderboard-row--highlight': isHighlighted(entry.player),
          'border border-warning': isFreshEntry(entry.rank),
        }"
      >
        <div class="d-flex align-items-center gap-2 min-w-0">
          <span
            class="badge rounded-pill"
            :class="entry.rank === 1 ? 'text-bg-warning text-dark' : entry.rank <= 3 ? 'text-bg-info text-dark' : 'text-bg-secondary'"
          >
            #{{ entry.rank }}
          </span>
          <span class="fw-semibold text-truncate">{{ entry.player.displayName }}</span>
          <i
            v-if="entry.player.isRegistered"
            class="bi bi-patch-check-fill text-info small flex-shrink-0"
            title="Registered account"
          ></i>
        </div>

        <div class="d-flex align-items-center gap-2 flex-shrink-0">
          <span
            v-if="showDeltaPoints && entry.player.lastRoundPoints && entry.player.lastRoundPoints > 0"
            class="badge text-bg-success"
          >
            +{{ entry.player.lastRoundPoints }}
          </span>
          <span class="fw-bold text-light">{{ entry.player.totalScore.toLocaleString() }} pts</span>
        </div>
      </div>
    </div>
  </div>
</template>
