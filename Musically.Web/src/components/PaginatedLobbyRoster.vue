<script setup lang="ts">
import { computed, onMounted, onUnmounted, ref, watch } from 'vue';
import type { PlayerSummaryDto } from '@/types/game';

const props = withDefaults(
  defineProps<{
    players: PlayerSummaryDto[];
    totalCount: number;
    page: number;
    totalPages: number;
    pageSize?: number;
    emptyText?: string;
    autoScrollIntervalMs?: number;
  }>(),
  {
    pageSize: 10,
    emptyText: 'Waiting for players to scan the QR code or enter the room code...',
    autoScrollIntervalMs: 4500,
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
      <div class="d-flex align-items-center gap-2">
        <h3 class="h6 text-uppercase text-secondary fw-semibold mb-0">
          Joined Players
        </h3>
        <span class="badge text-bg-dark border border-secondary-subtle text-warning">
          {{ totalCount }}
        </span>
      </div>

      <div v-if="safeTotalPages > 1" class="d-flex align-items-center gap-2">
        <button
          type="button"
          class="btn btn-sm btn-outline-secondary"
          :title="autoScrollPaused ? 'Resume auto-scroll' : 'Pause auto-scroll'"
          @click="toggleAutoScroll"
        >
          <i class="bi" :class="autoScrollPaused ? 'bi-play-fill' : 'bi-pause-fill'"></i>
        </button>
        <div class="btn-group btn-group-sm" role="group" aria-label="Lobby player pagination">
          <button
            type="button"
            class="btn btn-outline-light"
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
            class="btn btn-outline-light"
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

    <ul v-else class="list-unstyled d-flex flex-column gap-2 mb-0">
      <li
        v-for="(player, idx) in players"
        :key="player.playerId"
        class="ms-leaderboard-row d-flex align-items-center justify-content-between px-3 py-2 rounded-3"
      >
        <div class="d-flex align-items-center gap-2 min-w-0">
          <span class="badge rounded-pill text-bg-secondary">#{{ startIndex + idx + 1 }}</span>
          <span class="fw-semibold text-truncate">{{ player.displayName }}</span>
          <span
            v-if="player.isRegistered"
            class="badge text-bg-dark border border-info-subtle text-info small"
            title="Verified Registered Account"
          >
            <i class="bi bi-patch-check-fill"></i>
          </span>
        </div>
        <span class="small text-secondary">Ready</span>
      </li>
    </ul>
  </div>
</template>
