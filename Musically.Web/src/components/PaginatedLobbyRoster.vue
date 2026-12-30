<script setup lang="ts">
import { BadgeCheck, ChevronLeft, ChevronRight, Pause, Play, Users } from '@lucide/vue';
import { computed, onMounted, onUnmounted, shallowRef, watch } from 'vue';
import type { PlayerSummaryDto, RoomTeamDto } from '@/types/game';

const props = withDefaults(
  defineProps<{
    players: readonly PlayerSummaryDto[];
    totalCount: number;
    page: number;
    totalPages: number;
    pageSize?: number;
    emptyText?: string;
    autoScrollIntervalMs?: number;
    teamsMode?: boolean;
    teams?: readonly RoomTeamDto[];
    showTeamMembers?: boolean;
  }>(),
  {
    pageSize: 10,
    emptyText: 'Waiting for players to scan the QR code or enter the room code...',
    autoScrollIntervalMs: 4500,
    teamsMode: false,
    teams: () => [],
    showTeamMembers: true,
  },
);

const emit = defineEmits<{
  (e: 'update:page', nextPage: number): void;
}>();

const autoScrollPaused = shallowRef(false);
const hovering = shallowRef(false);
let autoTimerId: ReturnType<typeof setInterval> | null = null;

const safeTotalPages = computed(() => Math.max(1, props.totalPages));
const safePage = computed(() => Math.min(safeTotalPages.value, Math.max(1, props.page)));
const startIndex = computed(() => (safePage.value - 1) * props.pageSize);
const hasTeamRows = computed(() => props.teamsMode || props.players.some((p) => p.isTeam));

function goToPage(next: number): void {
  const clamped = ((next - 1 + safeTotalPages.value) % safeTotalPages.value) + 1;
  emit('update:page', clamped);
}

function goPrev(): void {
  restartAutoTimer();
  goToPage(safePage.value - 1);
}

function goNext(): void {
  restartAutoTimer();
  goToPage(safePage.value + 1);
}

function toggleAutoScroll(): void {
  autoScrollPaused.value = !autoScrollPaused.value;
}

function stopAutoTimer(): void {
  if (autoTimerId !== null) {
    clearInterval(autoTimerId);
    autoTimerId = null;
  }
}

function restartAutoTimer(): void {
  stopAutoTimer();
  if (safeTotalPages.value <= 1 || props.autoScrollIntervalMs <= 0) {
    return;
  }
  autoTimerId = setInterval(() => {
    if (!autoScrollPaused.value && !hovering.value && safeTotalPages.value > 1) {
      goToPage(safePage.value + 1);
    }
  }, props.autoScrollIntervalMs);
}

watch(
  () => [props.totalPages, props.autoScrollIntervalMs],
  () => {
    restartAutoTimer();
  },
);

onMounted(() => {
  restartAutoTimer();
});

onUnmounted(() => {
  stopAutoTimer();
});
</script>

<template>
  <div
    @mouseenter="hovering = true"
    @mouseleave="hovering = false"
  >
    <div class="flex items-center justify-between flex-wrap gap-2 mb-3">
      <div class="flex items-baseline gap-2">
        <h3 class="text-sm text-ink-muted font-semibold mb-0">
          {{ hasTeamRows ? 'Joined Teams & Players' : 'Joined Players' }}
        </h3>
        <span class="text-xs text-ink-muted font-mono">
          {{ totalCount }}
        </span>
      </div>

      <div v-if="safeTotalPages > 1" class="flex items-center gap-2">
        <button
          type="button"
          class="ms-btn ms-btn-sm ms-btn-ghost p-1.5"
          :title="autoScrollPaused ? 'Resume auto-scroll' : 'Pause auto-scroll'"
          :aria-label="autoScrollPaused ? 'Resume auto-scroll' : 'Pause auto-scroll'"
          @click="toggleAutoScroll"
        >
          <Play v-if="autoScrollPaused" :size="14" aria-hidden="true" />
          <Pause v-else :size="14" aria-hidden="true" />
        </button>
        <div class="inline-flex items-stretch" role="group" aria-label="Lobby player pagination">
          <button
            type="button"
            class="ms-btn ms-btn-sm ms-btn-ghost rounded-r-none px-2"
            aria-label="Previous players page"
            @click="goPrev"
          >
            <ChevronLeft :size="14" aria-hidden="true" />
          </button>
          <span
            class="inline-flex items-center px-2.5 text-xs font-mono text-ink bg-canvas border-y border-white/20"
          >
            {{ safePage }} / {{ safeTotalPages }}
          </span>
          <button
            type="button"
            class="ms-btn ms-btn-sm ms-btn-ghost rounded-l-none px-2"
            aria-label="Next players page"
            @click="goNext"
          >
            <ChevronRight :size="14" aria-hidden="true" />
          </button>
        </div>
      </div>
    </div>

    <div v-if="players.length === 0" class="text-center text-ink-muted py-6 text-sm">
      {{ emptyText }}
    </div>

    <ul v-else class="list-none p-0 flex flex-col gap-2 mb-0" data-testid="stage-lobby-roster-list">
      <li
        v-for="(player, idx) in players"
        :key="player.playerId"
        class="ms-leaderboard-row flex flex-col gap-2 px-3 py-2 rounded-lg"
      >
        <div class="flex items-center justify-between gap-2">
          <div class="flex items-center gap-2 min-w-0">
            <span class="text-xs font-mono text-ink-muted min-w-8">
              #{{ startIndex + idx + 1 }}
            </span>
            <Users
              v-if="player.isTeam"
              :size="14"
              class="text-accent shrink-0"
              aria-label="Team"
            />
            <span class="font-semibold truncate">{{ player.displayName }}</span>
            <span
              v-if="player.isTeam && player.teamCode"
              class="ms-badge bg-canvas border border-accent/60 text-accent font-mono shrink-0"
            >
              {{ player.teamCode }}
            </span>
            <BadgeCheck
              v-if="player.isRegistered"
              :size="14"
              class="text-info shrink-0"
              aria-label="Verified Registered Account"
            />
          </div>
          <span class="text-xs text-ink-muted shrink-0">
            {{
              player.isTeam
                ? `${player.teamMembers?.length ?? 0} member${(player.teamMembers?.length ?? 0) === 1 ? '' : 's'}`
                : 'Ready'
            }}
          </span>
        </div>
        <div
          v-if="props.showTeamMembers && player.isTeam && player.teamMembers?.length"
          class="flex flex-wrap gap-1.5 pl-8"
          data-testid="stage-lobby-team-members"
        >
          <span
            v-for="member in player.teamMembers"
            :key="member.playerId"
            class="ms-badge bg-canvas border border-white/20 text-ink font-normal"
          >
            {{ member.displayName }}
          </span>
        </div>
      </li>
    </ul>
  </div>
</template>
