<script setup lang="ts">
import { computed } from 'vue';
import type { PlayerSummaryDto } from '@/types/game';

const props = withDefaults(
  defineProps<{
    players: readonly PlayerSummaryDto[];
    title?: string;
    emptyText?: string;
    showLastSongPoints?: boolean;
    showPodium?: boolean;
    highlightDisplayName?: string | null;
    maxEntries?: number;
  }>(),
  {
    title: 'Standings',
    emptyText: 'No players on the board yet.',
    showLastSongPoints: false,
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
  const target = props.highlightDisplayName.trim().toLowerCase();
  if (player.displayName.trim().toLowerCase() === target) {
    return true;
  }
  return (
    player.isTeam === true &&
    Array.isArray(player.teamMembers) &&
    player.teamMembers.some((member) => member.displayName.trim().toLowerCase() === target)
  );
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
            <i
              v-if="entry.player.isTeam"
              class="bi bi-people-fill text-warning me-1 small"
              title="Team"
            ></i>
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
          <ul
            v-if="entry.player.isTeam && entry.player.teamMembers?.length"
            class="list-unstyled mb-0 mt-2 small text-secondary text-start"
            data-testid="podium-team-members"
          >
            <li
              v-for="member in entry.player.teamMembers"
              :key="member.playerId"
              class="d-flex justify-content-between gap-2 text-truncate"
            >
              <span class="text-truncate">{{ member.displayName }}</span>
              <span class="font-monospace flex-shrink-0">{{ member.totalScore.toLocaleString() }}</span>
            </li>
          </ul>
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
        class="ms-leaderboard-row px-3 py-2 d-flex flex-column gap-1"
        :class="{ 'ms-leaderboard-row--highlight': isHighlighted(player) }"
      >
        <div class="d-flex align-items-center justify-content-between gap-2">
          <div class="d-flex align-items-center gap-2 min-w-0 flex-grow-1">
            <span
              class="small font-monospace fw-bold flex-shrink-0"
              :class="idx === 0 ? 'text-warning' : 'text-secondary'"
              style="min-width: 1.75rem"
            >
              #{{ idx + 1 }}
            </span>
            <i
              v-if="player.isTeam"
              class="bi bi-people-fill text-warning small flex-shrink-0"
              title="Team"
            ></i>
            <span class="fw-semibold text-truncate">{{ player.displayName }}</span>
            <i
              v-if="player.isRegistered"
              class="bi bi-patch-check-fill text-info small flex-shrink-0"
              title="Registered account"
            ></i>
          </div>

          <div class="d-flex align-items-center gap-2 flex-shrink-0">
            <span
              v-if="showLastSongPoints && player.lastSongPoints && player.lastSongPoints > 0"
              class="small fw-semibold text-success font-monospace"
            >
              +{{ player.lastSongPoints }}
            </span>
            <span class="fw-bold text-light font-monospace">{{ player.totalScore.toLocaleString() }} pts</span>
          </div>
        </div>
        <ul
          v-if="player.isTeam && player.teamMembers?.length"
          class="list-unstyled mb-0 ps-4 small text-secondary"
          data-testid="leaderboard-team-members"
        >
          <li
            v-for="member in player.teamMembers"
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
