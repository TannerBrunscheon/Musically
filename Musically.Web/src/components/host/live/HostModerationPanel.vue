<script setup lang="ts">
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
  <section class="ms-card p-4 d-flex flex-column gap-3">
    <div class="d-flex justify-content-between align-items-center flex-wrap gap-2">
      <div>
        <h2 class="h5 fw-bold mb-1">Players &amp; Live Moderation</h2>
        <div class="small text-secondary">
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
        class="btn btn-sm ms-btn-ghost"
        :disabled="resolvedLoading || resolvedBusy"
        @click="handleRefresh"
      >
        {{ resolvedLoading ? 'Refreshing...' : 'Refresh Roster' }}
      </button>
    </div>

    <div class="d-flex align-items-center justify-content-between flex-wrap gap-2">
      <input
        v-model="resolvedSearchValue"
        type="search"
        class="form-control form-control-sm bg-dark text-light border-secondary"
        style="max-width: 22rem"
        placeholder="Search players by display name..."
        aria-label="Search players by display name"
        @input="handleSearchInput"
      />
      <div class="d-flex align-items-center gap-3 flex-wrap">
        <div class="form-check form-switch mb-0">
          <input
            id="moderationHideOffline"
            v-model="hideOffline"
            type="checkbox"
            role="switch"
            class="form-check-input"
            data-testid="moderation-hide-offline-toggle"
          />
          <label class="form-check-label small text-light" for="moderationHideOffline">
            Hide offline
          </label>
        </div>
        <span v-if="resolvedRoster" class="small text-secondary font-monospace">
          {{ visiblePlayers.length }} shown
          <template v-if="hiddenOfflineCount > 0">
            &middot; {{ hiddenOfflineCount }} offline hidden
          </template>
        </span>
      </div>
    </div>

    <div v-if="resolvedErrorMessage" class="alert alert-danger py-2 small mb-0">
      {{ resolvedErrorMessage }}
    </div>

    <div v-if="resolvedLoading && !resolvedRoster" class="text-secondary small py-4 text-center">
      Loading player roster...
    </div>

    <div v-else-if="!resolvedRoster || visiblePlayers.length === 0" class="text-secondary small py-3">
      {{
        resolvedSearchValue.trim()
          ? 'No players match your search.'
          : hiddenOfflineCount > 0
            ? 'All players on this page are offline. Toggle "Hide offline" off to view them.'
            : 'No players have joined this room yet.'
      }}
    </div>

    <div v-else class="d-flex flex-column gap-2">
      <div
        v-for="player in visiblePlayers"
        :key="player.playerId"
        class="ms-subcard p-3 d-flex flex-column gap-2"
      >
        <div class="d-flex justify-content-between align-items-center flex-wrap gap-2">
          <div class="d-flex align-items-center gap-2 min-w-0">
            <span
              class="ms-status-dot"
              :class="player.isConnected ? 'bg-success' : 'bg-secondary'"
              :title="player.isConnected ? 'Connected' : 'Disconnected'"
            ></span>
            <div class="min-w-0">
              <div class="fw-semibold text-light text-truncate">
                {{ player.displayName }}
                <span class="small fw-normal text-secondary ms-1">
                  &middot; {{ player.isRegistered ? 'Account' : 'Guest' }}
                </span>
                <span
                  v-if="props.teamsMode && teamByPlayerId.get(player.playerId)"
                  class="badge bg-dark border border-warning text-warning font-monospace ms-2"
                  data-testid="moderation-player-team-badge"
                >
                  <i class="bi bi-people-fill me-1"></i>{{ teamByPlayerId.get(player.playerId)!.name }} ({{ teamByPlayerId.get(player.playerId)!.teamCode }})
                </span>
                <span
                  v-else-if="props.teamsMode"
                  class="badge bg-dark border border-secondary text-secondary ms-2"
                >
                  Solo
                </span>
              </div>
              <div class="small text-secondary d-flex flex-wrap gap-2">
                <span>{{ player.isConnected ? 'Online' : 'Offline' }}</span>
                <template v-if="isActivePlay">
                  <span>&middot;</span>
                  <span
                    :class="
                      player.hasSolvedTitle && player.hasSolvedArtist
                        ? 'text-success'
                        : player.hasSolvedTitle || player.hasSolvedArtist
                          ? 'text-info'
                          : 'text-secondary'
                    "
                  >
                    {{ solveSummaryLabel(player) }}
                  </span>
                </template>
              </div>
            </div>
          </div>

          <!-- Scores & Moderation Actions -->
          <div class="d-flex align-items-center flex-wrap gap-3">
            <div class="d-flex align-items-center gap-3 small font-monospace">
              <span class="text-secondary">
                Song <strong class="text-light">{{ player.currentSongScore }}</strong>
              </span>
              <span class="text-secondary">
                Round <strong class="text-light">{{ player.currentRoundScore }}</strong>
              </span>
              <span class="text-secondary">
                Game <strong class="text-warning">{{ player.totalScore.toLocaleString() }}</strong>
              </span>
            </div>

            <div class="d-flex align-items-center gap-1">
              <button
                type="button"
                class="btn btn-sm ms-btn-ghost py-0 px-2"
                :class="mutedChatSet.has(player.playerId) ? 'text-success' : 'text-warning'"
                :disabled="resolvedBusy"
                :aria-label="mutedChatSet.has(player.playerId) ? `Unmute chat for ${player.displayName}` : `Mute chat for ${player.displayName}`"
                data-testid="moderation-chat-mute-btn"
                @click="emit('toggle-chat-mute', player.playerId, !mutedChatSet.has(player.playerId))"
              >
                {{ mutedChatSet.has(player.playerId) ? 'Unmute Chat' : 'Mute Chat' }}
              </button>

              <button
                type="button"
                class="btn btn-sm ms-btn-ghost py-0 px-2"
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
                  class="btn btn-sm btn-danger py-0 px-2 fw-semibold"
                  :disabled="resolvedBusy"
                  @click="confirmKick(player.playerId)"
                >
                  Confirm Kick
                </button>
                <button
                  type="button"
                  class="btn btn-sm ms-btn-ghost py-0 px-2"
                  :disabled="resolvedBusy"
                  @click="confirmingKickPlayerId = null"
                >
                  Cancel
                </button>
              </template>
              <button
                v-else
                type="button"
                class="btn btn-sm ms-btn-ghost text-danger py-0 px-2"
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
          class="pt-2 border-top border-secondary-subtle d-flex align-items-center flex-wrap gap-2"
        >
          <select
            :id="`adj-round-${player.playerId}`"
            v-model.number="editRoundNumber"
            class="form-select form-select-sm bg-dark text-light border-secondary"
            style="width: auto"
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
            class="form-control form-control-sm bg-dark text-light border-secondary font-monospace"
            style="width: 6.5rem"
            aria-label="Points amount"
            :disabled="resolvedBusy"
          />

          <button
            type="button"
            class="btn btn-sm ms-btn-ghost fw-bold px-3"
            :disabled="resolvedBusy || !editAmount || editAmount <= 0"
            :aria-label="`Subtract points from ${player.displayName}`"
            @click="submitScoreAdjustment(player.playerId, -1)"
          >
            &minus;
          </button>

          <button
            type="button"
            class="btn btn-sm ms-btn-ghost fw-bold px-3"
            :disabled="resolvedBusy || !editAmount || editAmount <= 0"
            :aria-label="`Add points to ${player.displayName}`"
            @click="submitScoreAdjustment(player.playerId, 1)"
          >
            +
          </button>

          <span
            v-if="props.teamsMode"
            class="small text-warning ms-1"
            data-testid="teams-adjustment-hint"
          >
            <i class="bi bi-people-fill me-1"></i>Applies to the player's team total
          </span>
        </div>
      </div>

      <!-- Pagination -->
      <div
        v-if="resolvedRoster.totalPages > 1"
        class="d-flex justify-content-between align-items-center pt-2"
      >
        <span class="small text-secondary font-monospace">
          Page {{ resolvedRoster.page }} of {{ resolvedRoster.totalPages }}
        </span>
        <div class="d-flex gap-2">
          <button
            type="button"
            class="btn btn-sm ms-btn-ghost"
            :disabled="resolvedLoading || resolvedBusy || resolvedRoster.page <= 1"
            @click="handlePageChange(resolvedRoster.page - 1)"
          >
            Previous
          </button>
          <button
            type="button"
            class="btn btn-sm ms-btn-ghost"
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
