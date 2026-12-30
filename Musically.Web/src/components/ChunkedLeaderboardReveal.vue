<script setup lang="ts">
import { Pause, Play, Users } from '@lucide/vue';
import { computed, onMounted, onScopeDispose, shallowRef, watch } from 'vue';
import type { PlayerSummaryDto } from '@/types/game';
import {
  buildBottomUpRevealSteps,
  type RankedPlayerEntry,
} from '@/utils/scoreboardReveal';

const PODIUM_VISUAL_ORDER = [2, 1, 3] as const;

const {
  players,
  title = 'Standings',
  emptyText = 'No players scored yet.',
  revealedStepIndex,
  immediate = false,
  showDeltaPoints = true,
  showPodium = false,
  showPodiumOnComplete = false,
  highlightDisplayName = null,
  autoPaginateAfterComplete = false,
  pageSize = 10,
  autoPaginateIntervalMs = 4500,
  showTeamMembers = true,
} = defineProps<{
  players: PlayerSummaryDto[];
  title?: string;
  emptyText?: string;
  revealedStepIndex?: number;
  immediate?: boolean;
  showDeltaPoints?: boolean;
  showPodium?: boolean;
  showPodiumOnComplete?: boolean;
  highlightDisplayName?: string | null;
  autoPaginateAfterComplete?: boolean;
  pageSize?: number;
  autoPaginateIntervalMs?: number;
  showTeamMembers?: boolean;
}>();

const currentPage = shallowRef(0);
const paginationPaused = shallowRef(false);
let pageTimerId: ReturnType<typeof setInterval> | null = null;

const steps = computed(() => buildBottomUpRevealSteps(players));
const podiumEnabled = computed(() => showPodium || showPodiumOnComplete);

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

/**
 * Top-3 podium slots ordered visually left-to-right as 2nd | 1st | 3rd (2-1-3).
 * Each slot flips from a suspense pedestal to the player card as the server ticks 3rd -> 2nd -> 1st.
 */
const podiumSlots = computed(() => {
  if (!podiumEnabled.value || players.length === 0) {
    return [];
  }

  return PODIUM_VISUAL_ORDER.filter((rank) => rank <= players.length).map((rank) => {
    const player = players[rank - 1]!;
    const revealed = revealedRankSet.value.has(rank);
    const isFresh =
      revealed &&
      !isRevealComplete.value &&
      revealedRankSet.value.get(rank) === revealedStepCount.value - 1;
    return {
      rank,
      player,
      revealed,
      isFresh,
      label: rank === 1 ? '#1 Winner' : rank === 2 ? '#2 Second' : '#3 Third',
    };
  });
});

/**
 * List rows underneath the podium: when podium is enabled, show ranks #4..#N only
 * (so Top 3 appear exclusively on the 2-1-3 podium); otherwise show all revealed ranks #1..#N.
 */
const allVisibleEntries = computed<RankedPlayerEntry[]>(() => {
  const startIdx = podiumEnabled.value ? 3 : 0;
  const result: RankedPlayerEntry[] = [];
  for (let i = startIdx; i < players.length; i += 1) {
    const rank = i + 1;
    if (revealedRankSet.value.has(rank)) {
      result.push({ rank, player: players[i]! });
    }
  }
  return result;
});

const isPaginating = computed(
  () =>
    autoPaginateAfterComplete &&
    isRevealComplete.value &&
    pageSize > 0 &&
    allVisibleEntries.value.length > pageSize,
);

const totalPages = computed(() =>
  isPaginating.value ? Math.ceil(allVisibleEntries.value.length / pageSize) : 1,
);

const safeCurrentPage = computed(() =>
  totalPages.value > 0 ? currentPage.value % totalPages.value : 0,
);

const visibleEntries = computed<RankedPlayerEntry[]>(() => {
  if (!isPaginating.value) {
    return allVisibleEntries.value;
  }
  const start = safeCurrentPage.value * pageSize;
  return allVisibleEntries.value.slice(start, start + pageSize);
});

function stopPageTimer(): void {
  if (pageTimerId !== null) {
    clearInterval(pageTimerId);
    pageTimerId = null;
  }
}

function syncPageTimer(): void {
  stopPageTimer();
  if (!isPaginating.value) {
    currentPage.value = 0;
    paginationPaused.value = false;
    return;
  }
  if (paginationPaused.value || autoPaginateIntervalMs <= 0) {
    return;
  }
  pageTimerId = setInterval(() => {
    if (!isPaginating.value || paginationPaused.value) {
      stopPageTimer();
      return;
    }
    currentPage.value = (currentPage.value + 1) % totalPages.value;
  }, autoPaginateIntervalMs);
}

function togglePaginationPaused(): void {
  paginationPaused.value = !paginationPaused.value;
}

watch([isPaginating, totalPages, paginationPaused], () => {
  if (currentPage.value >= totalPages.value) {
    currentPage.value = 0;
  }
  syncPageTimer();
});

onMounted(() => {
  syncPageTimer();
});

onScopeDispose(() => {
  stopPageTimer();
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
  if (rank === 1) return 'text-accent';
  if (rank === 2) return 'text-ink';
  return 'text-amber-500';
}

defineExpose({
  revealedStepCount,
  isRevealComplete,
});
</script>

<template>
  <div class="flex flex-col gap-3">
    <div class="flex justify-between items-center flex-wrap gap-2">
      <h3 class="text-sm text-ink-muted font-semibold mb-0">{{ title }}</h3>
      <div class="flex items-center gap-2">
        <span class="text-xs text-ink-muted font-mono">
          {{ playerCountLabel }}
          <template v-if="isPaginating">
            &middot; Page {{ safeCurrentPage + 1 }} / {{ totalPages }}
          </template>
        </span>
        <button
          v-if="isPaginating"
          type="button"
          class="ms-btn ms-btn-sm ms-btn-ghost py-0.5 px-2"
          :aria-pressed="paginationPaused"
          :aria-label="
            paginationPaused
              ? 'Resume leaderboard auto-pagination'
              : 'Pause leaderboard auto-pagination'
          "
          data-testid="leaderboard-pagination-toggle"
          @click="togglePaginationPaused"
        >
          <Play v-if="paginationPaused" :size="13" aria-hidden="true" />
          <Pause v-else :size="13" aria-hidden="true" />
          <span>{{ paginationPaused ? 'Play' : 'Pause' }}</span>
        </button>
      </div>
    </div>

    <div
      v-if="podiumSlots.length > 0"
      class="podium-grid"
      data-testid="podium-213"
    >
      <div
        v-for="slot in podiumSlots"
        :key="slot.rank"
        class="podium-slot"
        :class="[
          `podium-slot--${slot.rank}`,
          {
            'podium-slot--revealed': slot.revealed,
            'podium-slot--fresh': slot.isFresh,
            'podium-slot--highlight': slot.revealed && isHighlighted(slot.player),
          },
        ]"
        :data-testid="`podium-slot-${slot.rank}`"
      >
        <template v-if="slot.revealed">
          <div class="podium-rank text-xs uppercase font-bold" :class="podiumIconColor(slot.rank)">
            {{ slot.label }}
          </div>
          <div class="podium-name font-bold truncate inline-flex items-center justify-center gap-1 max-w-full">
            <Users
              v-if="slot.player.isTeam"
              :size="14"
              class="text-accent shrink-0"
              aria-label="Team"
            />
            <span class="truncate">{{ slot.player.displayName }}</span>
          </div>
          <div class="podium-score font-mono font-bold text-accent">
            {{ slot.player.totalScore.toLocaleString() }}
            <span class="podium-pts font-normal">pts</span>
          </div>
          <div
            v-if="showDeltaPoints && slot.player.lastSongPoints && slot.player.lastSongPoints > 0"
            class="podium-delta text-xs font-semibold text-success font-mono"
          >
            +{{ slot.player.lastSongPoints }}
          </div>
          <ul
            v-if="showTeamMembers && slot.player.isTeam && slot.player.teamMembers?.length"
            class="list-none p-0 mb-0 mt-2 w-full text-xs text-ink-muted text-left space-y-0.5"
            data-testid="podium-team-members"
          >
            <li
              v-for="member in slot.player.teamMembers"
              :key="member.playerId"
              class="flex justify-between gap-2"
            >
              <span class="truncate">{{ member.displayName }}</span>
              <span class="font-mono shrink-0">{{ member.totalScore.toLocaleString() }}</span>
            </li>
          </ul>
        </template>
        <template v-else>
          <div class="podium-rank text-xs uppercase font-semibold text-ink-muted">
            #{{ slot.rank }}
          </div>
          <div class="podium-hidden text-ink-muted font-mono">—</div>
        </template>
      </div>
    </div>

    <div v-if="players.length === 0" class="ms-subcard p-3 text-center text-ink-muted text-sm">
      {{ emptyText }}
    </div>

    <div v-else-if="visibleEntries.length > 0" class="flex flex-col gap-2" data-testid="chunked-reveal-list">
      <div
        v-for="entry in visibleEntries"
        :key="entry.player.playerId"
        class="ms-leaderboard-row px-3 py-2 flex flex-col gap-1"
        :class="{
          'ms-leaderboard-row--highlight': isHighlighted(entry.player),
          'border border-accent': isFreshEntry(entry.rank),
        }"
      >
        <div class="flex items-center justify-between gap-2">
          <div class="flex items-center gap-2 min-w-0 flex-1">
            <span
              class="text-xs font-mono font-bold shrink-0 rank-badge"
              :class="entry.rank === 1 ? 'text-accent' : 'text-ink-muted'"
            >
              #{{ entry.rank }}
            </span>
            <Users
              v-if="entry.player.isTeam"
              :size="14"
              class="text-accent shrink-0"
              aria-label="Team"
            />
            <span class="font-semibold truncate">{{ entry.player.displayName }}</span>
          </div>

          <div class="flex items-center gap-2 shrink-0">
            <span
              v-if="showDeltaPoints && entry.player.lastSongPoints && entry.player.lastSongPoints > 0"
              class="text-xs font-semibold text-success font-mono"
            >
              +{{ entry.player.lastSongPoints }}
            </span>
            <span class="font-bold text-ink font-mono">
              {{ entry.player.totalScore.toLocaleString() }} pts
            </span>
          </div>
        </div>
        <ul
          v-if="showTeamMembers && entry.player.isTeam && entry.player.teamMembers?.length"
          class="list-none p-0 mb-0 pl-6 text-xs text-ink-muted space-y-0.5"
          data-testid="leaderboard-team-members"
        >
          <li
            v-for="member in entry.player.teamMembers"
            :key="member.playerId"
            class="flex justify-between gap-2"
          >
            <span class="truncate">{{ member.displayName }}</span>
            <span class="font-mono shrink-0">{{ member.totalScore.toLocaleString() }} pts</span>
          </li>
        </ul>
      </div>
    </div>
  </div>
</template>

<style scoped>
.podium-grid {
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  align-items: end;
  gap: 0.75rem;
}

.podium-slot {
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  text-align: center;
  padding: 0.85rem 0.6rem;
  border-radius: 0.85rem;
  border: 1px dashed rgba(255, 255, 255, 0.16);
  background: rgba(255, 255, 255, 0.03);
}

@media (prefers-reduced-motion: no-preference) {
  .podium-slot {
    transition: transform 0.28s ease, border-color 0.28s ease, box-shadow 0.28s ease, background 0.28s ease;
  }
}

.podium-slot--1 {
  grid-column: 2;
  min-height: 9.5rem;
}

.podium-slot--2 {
  grid-column: 1;
  min-height: 7.75rem;
}

.podium-slot--3 {
  grid-column: 3;
  min-height: 6.75rem;
}

.podium-slot--revealed {
  border-style: solid;
  background: var(--color-surface);
}

.podium-slot--revealed.podium-slot--1 {
  border-color: rgba(255, 184, 0, 0.75);
  box-shadow: 0 3px 0 rgba(255, 184, 0, 0.35);
}

.podium-slot--revealed.podium-slot--2 {
  border-color: rgba(226, 232, 240, 0.45);
}

.podium-slot--revealed.podium-slot--3 {
  border-color: rgba(205, 127, 50, 0.55);
}

.podium-slot--fresh {
  transform: translateY(-4px);
  box-shadow: 0 3px 0 rgba(255, 184, 0, 0.4);
}

.podium-slot--highlight {
  outline: 2px solid var(--color-info, #ffb800);
}

.podium-rank {
  letter-spacing: 0.06em;
  margin-bottom: 0.2rem;
}

.podium-name {
  max-width: 100%;
  font-size: 1rem;
  color: #fff;
}

.podium-score {
  font-size: 1.25rem;
  line-height: 1.2;
  margin-top: 0.15rem;
}

.podium-pts {
  font-size: 0.8rem;
}

.podium-delta {
  margin-top: 0.1rem;
}

.podium-hidden {
  font-size: 1.25rem;
  opacity: 0.45;
}

.rank-badge {
  min-width: 2rem;
}
</style>
