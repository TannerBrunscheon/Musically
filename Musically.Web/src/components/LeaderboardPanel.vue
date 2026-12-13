<script setup lang="ts">
import { computed } from 'vue';
import type { PlayerSummaryDto } from '@/types/game';

const props = withDefaults(
  defineProps<{
    players: readonly PlayerSummaryDto[];
    title?: string;
    emptyText?: string;
    showLastRoundPoints?: boolean;
    showPodium?: boolean;
    highlightDisplayName?: string | null;
    maxEntries?: number;
  }>(),
  {
    title: 'Standings',
    emptyText: 'No players on the board yet.',
    showLastRoundPoints: false,
    showPodium: false,
    highlightDisplayName: null,
    maxEntries: 15,
  },
);

const rankedPlayers = computed(() => props.players.slice(0, props.maxEntries));

const podiumPlayers = computed(() => {
  if (!props.showPodium || rankedPlayers.value.length === 0) {
    return [];
  }
  return rankedPlayers.value.slice(0, 3).map((player, index) => ({
    rank: index + 1,
    player,
  }));
});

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

function podiumLabel(rank: number): string {
  if (rank === 1) return '1st Place';
  if (rank === 2) return '2nd Place';
  return '3rd Place';
}
</script>

<template>
  <div class="d-flex flex-column gap-3">
    <div v-if="title" class="d-flex justify-content-between align-items-baseline">
      <h2 class="h6 text-secondary fw-semibold mb-0">{{ title }}</h2>
      <span class="small text-secondary">
        Top {{ Math.min(maxEntries, Math.max(rankedPlayers.length, 15)) }}
      </span>
    </div>

    <div v-if="podiumPlayers.length > 0" class="row g-2">
      <div
        v-for="entry in podiumPlayers"
        :key="entry.player.playerId"
        class="col-12 col-sm-4"
      >
        <div class="ms-podium-card h-100" :class="`ms-podium-card--${entry.rank}`">
          <div class="small text-uppercase fw-semibold mb-1" :class="podiumIconColor(entry.rank)">
            <i class="bi bi-trophy-fill me-1"></i>{{ podiumLabel(entry.rank) }}
          </div>
          <div class="fw-bold text-truncate">
            {{ entry.player.displayName }}
            <i
              v-if="entry.player.isRegistered"
              class="bi bi-patch-check-fill text-info ms-1 small"
              title="Registered player"
            ></i>
          </div>
          <div class="fs-5 fw-bold text-warning mt-1">
            {{ entry.player.totalScore.toLocaleString() }} <span class="fs-6 fw-normal">pts</span>
          </div>
        </div>
      </div>
    </div>

    <div v-if="rankedPlayers.length === 0" class="ms-subcard p-3 text-center text-secondary small">
      {{ emptyText }}
    </div>

    <div v-else class="d-flex flex-column gap-2">
      <div
        v-for="(player, idx) in rankedPlayers"
        :key="player.playerId"
        class="ms-leaderboard-row px-3 py-2 d-flex align-items-center justify-content-between gap-2"
        :class="{ 'ms-leaderboard-row--highlight': isHighlighted(player) }"
      >
        <div class="d-flex align-items-center gap-2 min-w-0 flex-grow-1">
          <span
            class="small font-monospace fw-bold flex-shrink-0"
            :class="idx === 0 ? 'text-warning' : 'text-secondary'"
            style="min-width: 1.75rem"
          >
            #{{ idx + 1 }}
          </span>
          <span class="fw-semibold text-truncate">{{ player.displayName }}</span>
          <i
            v-if="player.isRegistered"
            class="bi bi-patch-check-fill text-info small flex-shrink-0"
            title="Registered account"
          ></i>
        </div>

        <div class="d-flex align-items-center gap-2 flex-shrink-0">
          <span
            v-if="showLastRoundPoints && player.lastRoundPoints && player.lastRoundPoints > 0"
            class="small fw-semibold text-success font-monospace"
          >
            +{{ player.lastRoundPoints }}
          </span>
          <span class="fw-bold text-light font-monospace">{{ player.totalScore.toLocaleString() }} pts</span>
        </div>
      </div>
    </div>
  </div>
</template>
