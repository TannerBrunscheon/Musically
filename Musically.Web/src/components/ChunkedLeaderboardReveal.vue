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
const isInstantMode = computed(() => props.immediate || props.stepIntervalMs <= 0);
const revealedStepCount = ref(
  isInstantMode.value ? steps.value.length : Math.min(1, steps.value.length),
);
const hasEmittedComplete = ref(false);
let revealTimerId: ReturnType<typeof setInterval> | null = null;

const isRevealComplete = computed(
  () => steps.value.length === 0 || revealedStepCount.value >= steps.value.length,
);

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

function scheduleStepTimer(): void {
  clearRevealTimer();
  if (steps.value.length <= 1 || isInstantMode.value || isRevealComplete.value) {
    return;
  }

  const interval = Math.max(300, props.stepIntervalMs);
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

function startRevealSequence(): void {
  clearRevealTimer();
  hasEmittedComplete.value = false;

  if (steps.value.length === 0 || isInstantMode.value) {
    revealedStepCount.value = steps.value.length;
    emitCompleteOnce();
    return;
  }

  revealedStepCount.value = 1;
  if (steps.value.length <= 1) {
    emitCompleteOnce();
    return;
  }

  scheduleStepTimer();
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
  () => [props.players, props.immediate, props.stepIntervalMs] as const,
  ([nextPlayers], [prevPlayers]) => {
    if (nextPlayers !== prevPlayers) {
      startRevealSequence();
      return;
    }

    if (isInstantMode.value) {
      clearRevealTimer();
      revealedStepCount.value = steps.value.length;
      emitCompleteOnce();
      return;
    }

    if (!isRevealComplete.value) {
      scheduleStepTimer();
    }
  },
);

onMounted(() => {
  startRevealSequence();
});

onUnmounted(() => {
  clearRevealTimer();
});

defineExpose({
  revealedStepCount,
  isRevealComplete,
});
</script>

<template>
  <div class="d-flex flex-column gap-3">
    <div class="d-flex justify-content-between align-items-baseline flex-wrap gap-2">
      <h3 class="h6 text-secondary fw-semibold mb-0">{{ title }}</h3>
      <span class="small text-secondary font-monospace">
        {{ players.length }} player{{ players.length === 1 ? '' : 's' }}
      </span>
    </div>

    <div v-if="podiumEntries.length > 0" class="row g-2">
      <div
        v-for="entry in podiumEntries"
        :key="entry.player.playerId"
        class="col-12 col-sm-4"
      >
        <div class="ms-podium-card h-100" :class="`ms-podium-card--${entry.rank}`">
          <div class="small text-uppercase fw-semibold mb-1" :class="podiumIconColor(entry.rank)">
            #{{ entry.rank }} Winner
          </div>
          <div class="fw-bold text-truncate">{{ entry.player.displayName }}</div>
          <div class="fs-5 fw-bold text-warning mt-1 font-monospace">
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
        <div class="d-flex align-items-center gap-2 min-w-0 flex-grow-1">
          <span
            class="small font-monospace fw-bold flex-shrink-0"
            :class="entry.rank === 1 ? 'text-warning' : 'text-secondary'"
            style="min-width: 1.75rem"
          >
            #{{ entry.rank }}
          </span>
          <span class="fw-semibold text-truncate">{{ entry.player.displayName }}</span>
        </div>

        <div class="d-flex align-items-center gap-2 flex-shrink-0">
          <span
            v-if="showDeltaPoints && entry.player.lastRoundPoints && entry.player.lastRoundPoints > 0"
            class="small fw-semibold text-success font-monospace"
          >
            +{{ entry.player.lastRoundPoints }}
          </span>
          <span class="fw-bold text-light font-monospace">
            {{ entry.player.totalScore.toLocaleString() }} pts
          </span>
        </div>
      </div>
    </div>
  </div>
</template>
