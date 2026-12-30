<script setup lang="ts">
import { BadgeCheck, Users } from '@lucide/vue';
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
  if (rank === 1) return 'text-accent';
  if (rank === 2) return 'text-ink';
  return 'text-ink-muted';
}

function podiumLabel(rank: number): string {
  if (rank === 1) return '1st Place';
  if (rank === 2) return '2nd Place';
  return '3rd Place';
}
</script>

<template>
  <div class="flex flex-col gap-3">
    <div v-if="title" class="flex justify-between items-baseline">
      <h2 class="text-sm text-ink-muted font-semibold mb-0">{{ title }}</h2>
      <span class="text-xs text-ink-muted">
        Top {{ Math.min(maxEntries, Math.max(rankedPlayers.length, 15)) }}
      </span>
    </div>

    <div v-if="podiumPlayers.length > 0" class="grid grid-cols-1 sm:grid-cols-3 gap-2">
      <div
        v-for="entry in podiumPlayers"
        :key="entry.player.playerId"
      >
        <div class="ms-podium-card h-full" :class="`ms-podium-card--${entry.rank}`">
          <div
            class="text-xs uppercase font-semibold mb-1"
            :class="podiumIconColor(entry.rank)"
          >
            {{ podiumLabel(entry.rank) }}
          </div>
          <div class="font-bold truncate inline-flex items-center justify-center gap-1 max-w-full">
            <Users
              v-if="entry.player.isTeam"
              :size="14"
              class="text-accent shrink-0"
              aria-label="Team"
            />
            <span class="truncate">{{ entry.player.displayName }}</span>
            <BadgeCheck
              v-if="entry.player.isRegistered"
              :size="14"
              class="text-info shrink-0"
              aria-label="Registered player"
            />
          </div>
          <div
            class="cp-mono text-xl font-bold mt-1 tabular-nums"
            :class="entry.rank === 1 ? 'text-accent' : 'text-ink'"
          >
            {{ entry.player.totalScore.toLocaleString() }}
            <span class="text-sm font-normal">pts</span>
          </div>
          <ul
            v-if="entry.player.isTeam && entry.player.teamMembers?.length"
            class="list-none p-0 mb-0 mt-2 text-xs text-ink-muted text-left space-y-0.5"
            data-testid="podium-team-members"
          >
            <li
              v-for="member in entry.player.teamMembers"
              :key="member.playerId"
              class="flex justify-between gap-2 truncate"
            >
              <span class="truncate">{{ member.displayName }}</span>
              <span class="font-mono shrink-0">{{ member.totalScore.toLocaleString() }}</span>
            </li>
          </ul>
        </div>
      </div>
    </div>

    <div v-if="rankedPlayers.length === 0" class="ms-subcard p-3 text-center text-ink-muted text-sm">
      {{ emptyText }}
    </div>

    <div v-else class="flex flex-col gap-2">
      <div
        v-for="(player, idx) in rankedPlayers"
        :key="player.playerId"
        class="ms-leaderboard-row px-3 py-2 flex flex-col gap-1"
        :class="{ 'ms-leaderboard-row--highlight': isHighlighted(player) }"
      >
        <div class="flex items-center justify-between gap-2">
          <div class="flex items-center gap-2 min-w-0 flex-1">
            <span
              class="text-xs cp-mono tabular-nums font-bold shrink-0 min-w-7"
              :class="idx === 0 ? 'text-accent' : 'text-ink-muted'"
            >
              #{{ idx + 1 }}
            </span>
            <Users
              v-if="player.isTeam"
              :size="14"
              class="text-accent shrink-0"
              aria-label="Team"
            />
            <span class="font-semibold truncate">{{ player.displayName }}</span>
            <BadgeCheck
              v-if="player.isRegistered"
              :size="14"
              class="text-info shrink-0"
              aria-label="Registered account"
            />
          </div>

          <div class="flex items-center gap-2 shrink-0">
            <span
              v-if="showLastSongPoints && player.lastSongPoints && player.lastSongPoints > 0"
              class="text-xs font-semibold text-success cp-mono tabular-nums"
            >
              +{{ player.lastSongPoints }}
            </span>
            <span class="font-bold text-ink cp-mono tabular-nums">{{ player.totalScore.toLocaleString() }} pts</span>
          </div>
        </div>
        <ul
          v-if="player.isTeam && player.teamMembers?.length"
          class="list-none p-0 mb-0 pl-6 text-xs text-ink-muted space-y-0.5"
          data-testid="leaderboard-team-members"
        >
          <li
            v-for="member in player.teamMembers"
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
