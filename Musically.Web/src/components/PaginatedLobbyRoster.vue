<script setup lang="ts">
import { computed, onMounted, onUnmounted, ref, watch } from 'vue';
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

const autoScrollPaused = ref(false);
const hovering = ref(false);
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
    <div class="d-flex align-items-center justify-content-between flex-wrap gap-2 mb-3">
      <div class="d-flex align-items-baseline gap-2">
        <h3 class="h6 text-secondary fw-semibold mb-0">
          {{ hasTeamRows ? 'Joined Teams & Players' : 'Joined Players' }}
        </h3>
        <span class="small text-secondary font-monospace">
          {{ totalCount }}
        </span>
      </div>

      <div v-if="safeTotalPages > 1" class="d-flex align-items-center gap-2">
        <button
          type="button"
          class="btn btn-sm btn-outline-secondary"
          :title="autoScrollPaused ? 'Resume auto-scroll' : 'Pause auto-scroll'"
          :aria-label="autoScrollPaused ? 'Resume auto-scroll' : 'Pause auto-scroll'"
          @click="toggleAutoScroll"
        >
          <i class="bi" :class="autoScrollPaused ? 'bi-play-fill' : 'bi-pause-fill'"></i>
        </button>
        <div class="btn-group btn-group-sm" role="group" aria-label="Lobby player pagination">
          <button
            type="button"
            class="btn ms-btn-ghost"
            aria-label="Previous players page"
            @click="goPrev"
          >
            <i class="bi bi-chevron-left"></i>
          </button>
          <span class="btn btn-dark disabled text-light opacity-100 border-secondary font-monospace">
            {{ safePage }} / {{ safeTotalPages }}
          </span>
          <button
            type="button"
            class="btn ms-btn-ghost"
            aria-label="Next players page"
            @click="goNext"
          >
            <i class="bi bi-chevron-right"></i>
          </button>
        </div>
      </div>
    </div>

    <div v-if="players.length === 0" class="text-center text-secondary py-4 small">
      {{ emptyText }}
    </div>

    <ul v-else class="list-unstyled d-flex flex-column gap-2 mb-0" data-testid="stage-lobby-roster-list">
      <li
        v-for="(player, idx) in players"
        :key="player.playerId"
        class="ms-leaderboard-row d-flex flex-column gap-2 px-3 py-2 rounded-3"
      >
        <div class="d-flex align-items-center justify-content-between gap-2">
          <div class="d-flex align-items-center gap-2 min-w-0">
            <span class="small font-monospace text-secondary" style="min-width: 2rem">
              #{{ startIndex + idx + 1 }}
            </span>
            <i
              v-if="player.isTeam"
              class="bi bi-people-fill text-warning small flex-shrink-0"
              title="Team"
            ></i>
            <span class="fw-semibold text-truncate">{{ player.displayName }}</span>
            <span
              v-if="player.isTeam && player.teamCode"
              class="badge bg-dark border border-warning text-warning font-monospace small flex-shrink-0"
            >
              {{ player.teamCode }}
            </span>
            <i
              v-if="player.isRegistered"
              class="bi bi-patch-check-fill text-info small"
              title="Verified Registered Account"
            ></i>
          </div>
          <span class="small text-secondary flex-shrink-0">
            {{
              player.isTeam
                ? `${player.teamMembers?.length ?? 0} member${(player.teamMembers?.length ?? 0) === 1 ? '' : 's'}`
                : 'Ready'
            }}
          </span>
        </div>
        <div
          v-if="props.showTeamMembers && player.isTeam && player.teamMembers?.length"
          class="d-flex flex-wrap gap-2 ps-4"
          data-testid="stage-lobby-team-members"
        >
          <span
            v-for="member in player.teamMembers"
            :key="member.playerId"
            class="badge bg-dark border border-secondary text-light fw-normal"
          >
            {{ member.displayName }}
          </span>
        </div>
      </li>
    </ul>
  </div>
</template>
