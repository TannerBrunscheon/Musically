<script setup lang="ts">
import { Users } from '@lucide/vue';
import { computed, onMounted, onScopeDispose, shallowRef } from 'vue';
import { useOptionalHostSession } from '@/composables/host/hostSessionContext';
import { useHostModeration } from '@/composables/host/useHostModeration';
import {
  type ModerationPlayerDto,
  type ModerationRosterPageDto,
  RoomStatus,
  type RoomTeamDto,
  ScoringMode,
} from '@/types/game';

const props = defineProps<{
  roster?: ModerationRosterPageDto | null;
  status?: RoomStatus;
  loading?: boolean;
  busy?: boolean;
  errorMessage?: string | null;
  teamsMode?: boolean;
  teams?: readonly RoomTeamDto[];
  mutedChatPlayerIds?: readonly string[];
}>();

const searchQuery = defineModel<string>('searchQuery', { default: '' });

const emit = defineEmits<{
  refresh: [page?: number];
  search: [query: string];
  'page-change': [page: number];
  'adjust-score': [
    playerId: string,
    gameRoundNumber: number,
    deltaPoints: number,
    reason: string | null,
  ];
  'kick-player': [playerId: string, reason: string | null];
  'toggle-chat-mute': [playerId: string, isMuted: boolean];
}>();

const mutedChatSet = computed(() => new Set(props.mutedChatPlayerIds ?? []));

const session = useOptionalHostSession();
const sessionMod = session
  ? useHostModeration({
      hub: session.hub,
      roomCode: session.roomCode,
      requireHostToken: session.requireHostToken,
    })
  : null;

const resolvedRoster = computed(() =>
  sessionMod ? sessionMod.moderationRoster.value : (props.roster ?? null),
);
const resolvedStatus = computed(() =>
  session ? session.live.status.value : (props.status ?? RoomStatus.Lobby),
);
const resolvedLoading = computed(() =>
  sessionMod ? sessionMod.moderationLoading.value : Boolean(props.loading),
);
const resolvedBusy = computed(() =>
  sessionMod ? sessionMod.moderationBusy.value : Boolean(props.busy),
);
const resolvedErrorMessage = computed(() =>
  sessionMod ? sessionMod.moderationError.value : (props.errorMessage ?? null),
);
const resolvedSearchValue = computed({
  get: () => (sessionMod ? sessionMod.moderationSearch.value : searchQuery.value),
  set: (value: string) => {
    if (sessionMod) {
      sessionMod.moderationSearch.value = value;
      return;
    }
    searchQuery.value = value;
  },
});

const editingPlayerId = shallowRef<string | null>(null);
const editRoundNumber = shallowRef(1);
const editAmount = shallowRef(100);
const confirmingKickPlayerId = shallowRef<string | null>(null);
const hideOffline = shallowRef(true);
let searchTimer: ReturnType<typeof setTimeout> | null = null;

const visiblePlayers = computed(() => {
  const players = resolvedRoster.value?.players ?? [];
  return hideOffline.value ? players.filter((p) => p.isConnected) : players;
});

const hiddenOfflineCount = computed(() => {
  if (!hideOffline.value) return 0;
  const players = resolvedRoster.value?.players ?? [];
  return players.filter((p) => !p.isConnected).length;
});

const availableRounds = computed<number[]>(() => {
  const maxRound = resolvedRoster.value?.currentGameRoundNumber ?? 0;
  if (maxRound <= 0) {
    return [];
  }
  return Array.from({ length: maxRound }, (_, i) => i + 1);
});

const isActivePlay = computed(
  () =>
    resolvedStatus.value === RoomStatus.Buffering ||
    resolvedStatus.value === RoomStatus.Playing ||
    resolvedStatus.value === RoomStatus.Paused,
);

const teamByPlayerId = computed(() => {
  const map = new Map<string, RoomTeamDto>();
  for (const team of props.teams ?? []) {
    for (const memberId of team.memberPlayerIds) {
      map.set(memberId, team);
    }
  }
  return map;
});

function dispatchSearch(query: string): void {
  if (sessionMod) {
    void sessionMod.loadModerationRoster(1, query);
    return;
  }
  emit('search', query);
}

function handleSearchInput(): void {
  if (searchTimer !== null) {
    clearTimeout(searchTimer);
  }
  searchTimer = setTimeout(() => {
    searchTimer = null;
    dispatchSearch(resolvedSearchValue.value);
  }, 180);
}

function handleRefresh(): void {
  const page = resolvedRoster.value?.page ?? 1;
  if (sessionMod) {
    void sessionMod.loadModerationRoster(page);
    return;
  }
  emit('refresh', page);
}

function handlePageChange(page: number): void {
  if (sessionMod) {
    void sessionMod.loadModerationRoster(page);
    return;
  }
  emit('page-change', page);
}

function openScoreEditor(player: ModerationPlayerDto): void {
  if (editingPlayerId.value === player.playerId) {
    editingPlayerId.value = null;
    return;
  }
  confirmingKickPlayerId.value = null;
  editingPlayerId.value = player.playerId;
  editRoundNumber.value = Math.max(1, resolvedRoster.value?.currentGameRoundNumber ?? 1);
  if (!Number.isFinite(editAmount.value) || editAmount.value <= 0) {
    editAmount.value = 100;
  }
}

function submitScoreAdjustment(playerId: string, sign: 1 | -1): void {
  const magnitude = Math.abs(Math.round(Number(editAmount.value)));
  if (!Number.isFinite(magnitude) || magnitude <= 0 || resolvedBusy.value) {
    return;
  }
  if (sessionMod) {
    void sessionMod.adjustPlayerScore(playerId, editRoundNumber.value, sign * magnitude, null);
    return;
  }
  emit('adjust-score', playerId, editRoundNumber.value, sign * magnitude, null);
}

function startKickConfirm(playerId: string): void {
  editingPlayerId.value = null;
  confirmingKickPlayerId.value = playerId;
}

function confirmKick(playerId: string): void {
  if (resolvedBusy.value) {
    return;
  }
  confirmingKickPlayerId.value = null;
  if (sessionMod) {
    void sessionMod.kickPlayer(playerId, null);
    return;
  }
  emit('kick-player', playerId, null);
}

function solveSummaryLabel(player: ModerationPlayerDto): string {
  if (player.hasSolvedTitle && player.hasSolvedArtist) {
    return 'Title + Artist solved';
  }
  if (player.hasSolvedTitle) {
    return 'Title solved';
  }
  if (player.hasSolvedArtist) {
    return 'Artist solved';
  }
  return 'Unsolved';
}

function roundScoreFor(player: ModerationPlayerDto, roundNumber: number): number {
  return player.roundScores[String(roundNumber)] ?? 0;
}

onMounted(() => {
  if (sessionMod) {
    void sessionMod.loadModerationRoster(sessionMod.moderationPage.value);
  }
});

onScopeDispose(() => {
  if (searchTimer !== null) {
    clearTimeout(searchTimer);
    searchTimer = null;
  }
});
</script>

<template>
  <section class="ms-card p-4 flex flex-col gap-3">
    <div class="flex justify-between items-center flex-wrap gap-2">
      <div>
        <h2 class="text-lg font-bold mb-1">Players &amp; Live Moderation</h2>
        <div class="text-xs text-ink-muted">
          Search players, adjust round scores (
          {{
            resolvedRoster?.scoringMode === ScoringMode.Relative
              ? 'Relative 1,000-pt rollup recomputes live'
              : 'Absolute totals recompute live'
          }}
          ), or remove disruptive players from the room.
        </div>
      </div>
      <button
        type="button"
        class="ms-btn ms-btn-sm ms-btn-ghost"
        :disabled="resolvedLoading || resolvedBusy"
        @click="handleRefresh"
      >
        {{ resolvedLoading ? 'Refreshing...' : 'Refresh Roster' }}
      </button>
    </div>

    <div class="flex items-center justify-between flex-wrap gap-2">
      <input
        v-model="resolvedSearchValue"
        type="search"
        class="ms-input ms-input-sm max-w-[22rem]"
        placeholder="Search players by display name..."
        aria-label="Search players by display name"
        @input="handleSearchInput"
      />
      <div class="flex items-center gap-3 flex-wrap">
        <label class="inline-flex items-center gap-2 text-xs text-ink cursor-pointer" for="moderationHideOffline">
          <input
            id="moderationHideOffline"
            v-model="hideOffline"
            type="checkbox"
            switch
            role="switch"
            class="ms-switch"
            data-testid="moderation-hide-offline-toggle"
          />
          <span>Hide offline</span>
        </label>
        <span v-if="resolvedRoster" class="text-xs text-ink-muted font-mono">
          {{ visiblePlayers.length }} shown
          <template v-if="hiddenOfflineCount > 0">
            &middot; {{ hiddenOfflineCount }} offline hidden
          </template>
        </span>
      </div>
    </div>

    <div v-if="resolvedErrorMessage" class="ms-alert ms-alert-danger py-2 text-xs mb-0">
      {{ resolvedErrorMessage }}
    </div>

    <div v-if="resolvedLoading && !resolvedRoster" class="text-ink-muted text-xs py-4 text-center">
      Loading player roster...
    </div>

    <div v-else-if="!resolvedRoster || visiblePlayers.length === 0" class="text-ink-muted text-xs py-3">
      {{
        resolvedSearchValue.trim()
          ? 'No players match your search.'
          : hiddenOfflineCount > 0
            ? 'All players on this page are offline. Toggle "Hide offline" off to view them.'
            : 'No players have joined this room yet.'
      }}
    </div>

    <div v-else class="flex flex-col gap-2">
      <div
        v-for="player in visiblePlayers"
        :key="player.playerId"
        class="ms-subcard p-3 flex flex-col gap-2"
      >
        <div class="flex justify-between items-center flex-wrap gap-2">
          <div class="flex items-center gap-2 min-w-0">
            <span
              class="ms-status-dot"
              :class="player.isConnected ? 'bg-success' : 'bg-white/30'"
              :title="player.isConnected ? 'Connected' : 'Disconnected'"
            ></span>
            <div class="min-w-0">
              <div class="font-semibold text-ink truncate flex items-center flex-wrap gap-1.5">
                <span>{{ player.displayName }}</span>
                <span class="text-xs font-normal text-ink-muted">
                  &middot; {{ player.isRegistered ? 'Account' : 'Guest' }}
                </span>
                <span
                  v-if="props.teamsMode && teamByPlayerId.get(player.playerId)"
                  class="ms-badge bg-canvas border border-accent text-accent font-mono"
                  data-testid="moderation-player-team-badge"
                >
                  <Users :size="11" aria-hidden="true" />
                  <span>{{ teamByPlayerId.get(player.playerId)!.name }} ({{ teamByPlayerId.get(player.playerId)!.teamCode }})</span>
                </span>
                <span
                  v-else-if="props.teamsMode"
                  class="ms-badge ms-badge-muted"
                >
                  Solo
                </span>
              </div>
              <div class="text-xs text-ink-muted flex flex-wrap gap-2">
                <span>{{ player.isConnected ? 'Online' : 'Offline' }}</span>
                <template v-if="isActivePlay">
                  <span>&middot;</span>
                  <span
                    :class="
                      player.hasSolvedTitle && player.hasSolvedArtist
                        ? 'text-success'
                        : player.hasSolvedTitle || player.hasSolvedArtist
                          ? 'text-info'
                          : 'text-ink-muted'
                    "
                  >
                    {{ solveSummaryLabel(player) }}
                  </span>
                </template>
              </div>
            </div>
          </div>

          <!-- Scores & Moderation Actions -->
          <div class="flex items-center flex-wrap gap-3">
            <div class="flex items-center gap-3 text-xs font-mono">
              <span class="text-ink-muted">
                Song <strong class="text-ink">{{ player.currentSongScore }}</strong>
              </span>
              <span class="text-ink-muted">
                Round <strong class="text-ink">{{ player.currentRoundScore }}</strong>
              </span>
              <span class="text-ink-muted">
                Game <strong class="text-accent">{{ player.totalScore.toLocaleString() }}</strong>
              </span>
            </div>

            <div class="flex items-center gap-1">
              <button
                type="button"
                class="ms-btn ms-btn-sm ms-btn-ghost py-0.5 px-2 text-xs"
                :class="mutedChatSet.has(player.playerId) ? 'text-success' : 'text-accent'"
                :disabled="resolvedBusy"
                :aria-label="mutedChatSet.has(player.playerId) ? `Unmute chat for ${player.displayName}` : `Mute chat for ${player.displayName}`"
                data-testid="moderation-chat-mute-btn"
                @click="emit('toggle-chat-mute', player.playerId, !mutedChatSet.has(player.playerId))"
              >
                {{ mutedChatSet.has(player.playerId) ? 'Unmute Chat' : 'Mute Chat' }}
              </button>

              <button
                type="button"
                class="ms-btn ms-btn-sm ms-btn-ghost py-0.5 px-2 text-xs"
                :disabled="resolvedBusy || availableRounds.length === 0"
                :title="
                  availableRounds.length === 0
                    ? 'Score adjustments unlock once Round 1 begins'
                    : `Adjust score for ${player.displayName}`
                "
                @click="openScoreEditor(player)"
              >
                {{ editingPlayerId === player.playerId ? 'Close' : 'Adjust Score' }}
              </button>

              <template v-if="confirmingKickPlayerId === player.playerId">
                <button
                  type="button"
                  class="ms-btn ms-btn-sm ms-btn-danger py-0.5 px-2 text-xs"
                  :disabled="resolvedBusy"
                  @click="confirmKick(player.playerId)"
                >
                  Confirm Kick
                </button>
                <button
                  type="button"
                  class="ms-btn ms-btn-sm ms-btn-ghost py-0.5 px-2 text-xs"
                  :disabled="resolvedBusy"
                  @click="confirmingKickPlayerId = null"
                >
                  Cancel
                </button>
              </template>
              <button
                v-else
                type="button"
                class="ms-btn ms-btn-sm ms-btn-ghost text-danger py-0.5 px-2 text-xs"
                :disabled="resolvedBusy"
                :aria-label="`Kick ${player.displayName}`"
                @click="startKickConfirm(player.playerId)"
              >
                Kick
              </button>
            </div>
          </div>
        </div>

        <!-- Inline Score Adjustment Form (Round selector + Amount box + Minus / Plus buttons) -->
        <div
          v-if="editingPlayerId === player.playerId && availableRounds.length > 0"
          class="pt-2 border-t border-white/10 flex items-center flex-wrap gap-2"
        >
          <select
            :id="`adj-round-${player.playerId}`"
            v-model.number="editRoundNumber"
            class="ms-select ms-select-sm w-auto"
            :aria-label="`Round for ${player.displayName} score adjustment`"
            :disabled="resolvedBusy"
          >
            <option v-for="r in availableRounds" :key="r" :value="r">
              Round {{ r }} ({{ roundScoreFor(player, r) }} pts)
            </option>
          </select>

          <input
            v-model.number="editAmount"
            type="number"
            min="1"
            step="1"
            class="ms-input ms-input-sm font-mono w-[6.5rem]"
            aria-label="Points amount"
            :disabled="resolvedBusy"
          />

          <button
            type="button"
            class="ms-btn ms-btn-sm ms-btn-ghost font-bold px-3"
            :disabled="resolvedBusy || !editAmount || editAmount <= 0"
            :aria-label="`Subtract points from ${player.displayName}`"
            @click="submitScoreAdjustment(player.playerId, -1)"
          >
            &minus;
          </button>

          <button
            type="button"
            class="ms-btn ms-btn-sm ms-btn-ghost font-bold px-3"
            :disabled="resolvedBusy || !editAmount || editAmount <= 0"
            :aria-label="`Add points to ${player.displayName}`"
            @click="submitScoreAdjustment(player.playerId, 1)"
          >
            +
          </button>

          <span
            v-if="props.teamsMode"
            class="text-xs text-accent ml-1 inline-flex items-center gap-1"
            data-testid="teams-adjustment-hint"
          >
            <Users :size="12" aria-hidden="true" />
            <span>Applies to the player's team total</span>
          </span>
        </div>
      </div>

      <!-- Pagination -->
      <div
        v-if="resolvedRoster.totalPages > 1"
        class="flex justify-between items-center pt-2"
      >
        <span class="text-xs text-ink-muted font-mono">
          Page {{ resolvedRoster.page }} of {{ resolvedRoster.totalPages }}
        </span>
        <div class="flex gap-2">
          <button
            type="button"
            class="ms-btn ms-btn-sm ms-btn-ghost"
            :disabled="resolvedLoading || resolvedBusy || resolvedRoster.page <= 1"
            @click="handlePageChange(resolvedRoster.page - 1)"
          >
            Previous
          </button>
          <button
            type="button"
            class="ms-btn ms-btn-sm ms-btn-ghost"
            :disabled="resolvedLoading || resolvedBusy || resolvedRoster.page >= resolvedRoster.totalPages"
            @click="handlePageChange(resolvedRoster.page + 1)"
          >
            Next
          </button>
        </div>
      </div>
    </div>
  </section>
</template>
