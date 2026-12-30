<script setup lang="ts">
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
    <div class="d-flex justify-content-between align-items-center flex-wrap gap-2">
      <h3 class="h6 text-secondary fw-semibold mb-0">{{ title }}</h3>
      <div class="d-flex align-items-center gap-2">
        <span class="small text-secondary font-monospace">
          {{ playerCountLabel }}
          <template v-if="isPaginating">
            &middot; Page {{ safeCurrentPage + 1 }} / {{ totalPages }}
          </template>
        </span>
        <button
          v-if="isPaginating"
          type="button"
          class="btn btn-sm ms-btn-ghost py-0 px-2 d-inline-flex align-items-center gap-1"
          :aria-pressed="paginationPaused"
          :aria-label="
            paginationPaused
              ? 'Resume leaderboard auto-pagination'
              : 'Pause leaderboard auto-pagination'
          "
          data-testid="leaderboard-pagination-toggle"
          @click="togglePaginationPaused"
        >
          <i class="bi" :class="paginationPaused ? 'bi-play-fill' : 'bi-pause-fill'" aria-hidden="true"></i>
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
          <div class="podium-rank small text-uppercase fw-bold" :class="podiumIconColor(slot.rank)">
            {{ slot.label }}
          </div>
          <div class="podium-name fw-bold text-truncate">
            <i
              v-if="slot.player.isTeam"
              class="bi bi-people-fill text-warning me-1 small"
              title="Team"
            ></i>
            {{ slot.player.displayName }}
          </div>
          <div class="podium-score font-monospace fw-bold text-warning">
            {{ slot.player.totalScore.toLocaleString() }}
            <span class="podium-pts fw-normal">pts</span>
          </div>
          <div
            v-if="showDeltaPoints && slot.player.lastSongPoints && slot.player.lastSongPoints > 0"
            class="podium-delta small fw-semibold text-success font-monospace"
          >
            +{{ slot.player.lastSongPoints }}
          </div>
          <ul
            v-if="showTeamMembers && slot.player.isTeam && slot.player.teamMembers?.length"
            class="list-unstyled mb-0 mt-2 w-100 small text-secondary text-start"
            data-testid="podium-team-members"
          >
            <li
              v-for="member in slot.player.teamMembers"
              :key="member.playerId"
              class="d-flex justify-content-between gap-2"
            >
              <span class="text-truncate">{{ member.displayName }}</span>
              <span class="font-monospace flex-shrink-0">{{ member.totalScore.toLocaleString() }}</span>
            </li>
          </ul>
        </template>
        <template v-else>
          <div class="podium-rank small text-uppercase fw-semibold text-secondary">
            #{{ slot.rank }}
          </div>
          <div class="podium-hidden text-secondary font-monospace">—</div>
        </template>
      </div>
    </div>

    <div v-if="players.length === 0" class="ms-subcard p-3 text-center text-secondary small">
      {{ emptyText }}
    </div>

    <div v-else-if="visibleEntries.length > 0" class="d-flex flex-column gap-2" data-testid="chunked-reveal-list">
      <div
        v-for="entry in visibleEntries"
        :key="entry.player.playerId"
        class="ms-leaderboard-row px-3 py-2 d-flex flex-column gap-1"
        :class="{
          'ms-leaderboard-row--highlight': isHighlighted(entry.player),
          'border border-warning': isFreshEntry(entry.rank),
        }"
      >
        <div class="d-flex align-items-center justify-content-between gap-2">
          <div class="d-flex align-items-center gap-2 min-w-0 flex-grow-1">
            <span
              class="small font-monospace fw-bold flex-shrink-0 rank-badge"
              :class="entry.rank === 1 ? 'text-warning' : 'text-secondary'"
            >
              #{{ entry.rank }}
            </span>
            <i
              v-if="entry.player.isTeam"
              class="bi bi-people-fill text-warning small flex-shrink-0"
              title="Team"
            ></i>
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
        <ul
          v-if="showTeamMembers && entry.player.isTeam && entry.player.teamMembers?.length"
          class="list-unstyled mb-0 ps-4 small text-secondary"
          data-testid="leaderboard-team-members"
        >
          <li
            v-for="member in entry.player.teamMembers"
            :key="member.playerId"
            class="d-flex justify-content-between gap-2"
          >
            <span class="text-truncate">{{ member.displayName }}</span>
            <span class="font-monospace flex-shrink-0">{{ member.totalScore.toLocaleString() }} pts</span>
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
  min-height: 9.5rem;
}

.podium-slot--2 {
  min-height: 7.75rem;
}

.podium-slot--3 {
  min-height: 6.75rem;
}

.podium-slot--revealed {
  border-style: solid;
  background: rgba(22, 27, 46, 0.92);
}

.podium-slot--revealed.podium-slot--1 {
  border-color: rgba(255, 193, 7, 0.75);
  box-shadow: 0 0 24px rgba(255, 193, 7, 0.22);
}

.podium-slot--revealed.podium-slot--2 {
  border-color: rgba(226, 232, 240, 0.45);
}

.podium-slot--revealed.podium-slot--3 {
  border-color: rgba(205, 127, 50, 0.55);
}

.podium-slot--fresh {
  transform: translateY(-4px);
  box-shadow: 0 0 28px rgba(255, 193, 7, 0.42);
}

.podium-slot--highlight {
  outline: 2px solid var(--bs-info, #0dcaf0);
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
