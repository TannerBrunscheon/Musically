<script setup lang="ts">
import { computed } from 'vue';
import type { PlayerSummaryDto } from '@/types/game';
import {
  buildBottomUpRevealSteps,
  type RankedPlayerEntry,
} from '@/utils/scoreboardReveal';

const {
  players,
  title = 'Standings',
  emptyText = 'No players scored yet.',
  revealedStepIndex,
  immediate = false,
  showDeltaPoints = true,
  showPodiumOnComplete = false,
  highlightDisplayName = null,
} = defineProps<{
  players: PlayerSummaryDto[];
  title?: string;
  emptyText?: string;
  revealedStepIndex?: number;
  immediate?: boolean;
  showDeltaPoints?: boolean;
  showPodiumOnComplete?: boolean;
  highlightDisplayName?: string | null;
}>();

const steps = computed(() => buildBottomUpRevealSteps(players));

const revealedStepCount = computed(() => {
  const total = steps.value.length;
  if (total === 0) {
    return 0;
  }
  if (immediate || revealedStepIndex === undefined) {
    return total;
  }
  return Math.max(0, Math.min(total, revealedStepIndex));
});

const isRevealComplete = computed(
  () => steps.value.length === 0 || revealedStepCount.value >= steps.value.length,
);

const playerCountLabel = computed(
  () => `${players.length} player${players.length === 1 ? '' : 's'}`,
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
  for (let i = 0; i < players.length; i += 1) {
    const rank = i + 1;
    if (revealedRankSet.value.has(rank)) {
      result.push({ rank, player: players[i]! });
    }
  }
  return result;
});

const podiumEntries = computed<RankedPlayerEntry[]>(() => {
  if (!showPodiumOnComplete || !isRevealComplete.value) {
    return [];
  }
  return players.slice(0, 3).map((player, idx) => ({ rank: idx + 1, player }));
});

const normalizedHighlight = computed(() => highlightDisplayName?.trim().toLowerCase() ?? null);

function isFreshEntry(rank: number): boolean {
  if (isRevealComplete.value) {
    return false;
  }
  const latestIdx = revealedStepCount.value - 1;
  return revealedRankSet.value.get(rank) === latestIdx;
}

function isHighlighted(player: PlayerSummaryDto): boolean {
  if (!normalizedHighlight.value) {
    return false;
  }
  return player.displayName.trim().toLowerCase() === normalizedHighlight.value;
}

function podiumIconColor(rank: number): string {
  if (rank === 1) return 'text-warning';
  if (rank === 2) return 'text-light';
  return 'text-warning-emphasis';
}

defineExpose({
  revealedStepCount,
  isRevealComplete,
});
</script>

<template>
  <div class="d-flex flex-column gap-3">
    <div class="d-flex justify-content-between align-items-baseline flex-wrap gap-2">
      <h3 class="h6 text-secondary fw-semibold mb-0">{{ title }}</h3>
      <span class="small text-secondary font-monospace">{{ playerCountLabel }}</span>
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
            class="small font-monospace fw-bold flex-shrink-0 rank-badge"
            :class="entry.rank === 1 ? 'text-warning' : 'text-secondary'"
          >
            #{{ entry.rank }}
          </span>
          <span class="fw-semibold text-truncate">{{ entry.player.displayName }}</span>
        </div>

        <div class="d-flex align-items-center gap-2 flex-shrink-0">
          <span
            v-if="showDeltaPoints && entry.player.lastSongPoints && entry.player.lastSongPoints > 0"
            class="small fw-semibold text-success font-monospace"
          >
            +{{ entry.player.lastSongPoints }}
          </span>
          <span class="fw-bold text-light font-monospace">
            {{ entry.player.totalScore.toLocaleString() }} pts
          </span>
        </div>
      </div>
    </div>
  </div>
</template>

<style scoped>
.rank-badge {
  min-width: 1.75rem;
}
</style>
