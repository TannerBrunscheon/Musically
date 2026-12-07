<script setup lang="ts">
import { computed, ref } from 'vue';
import {
  type ModerationPlayerDto,
  type ModerationRosterPageDto,
  RoomStatus,
  ScoringMode,
} from '@/types/game';

const props = defineProps<{
  roster: ModerationRosterPageDto | null;
  status: RoomStatus;
  loading: boolean;
  busy: boolean;
  errorMessage: string | null;
}>();

const searchQuery = defineModel<string>('searchQuery', { required: true });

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
}>();

const editingPlayerId = ref<string | null>(null);
const editRoundNumber = ref(1);
const editAmount = ref(100);
let searchTimer: ReturnType<typeof setTimeout> | null = null;

const availableRounds = computed<number[]>(() => {
  const maxRound = props.roster?.currentGameRoundNumber ?? 0;
  if (maxRound <= 0) {
    return [];
  }
  return Array.from({ length: maxRound }, (_, i) => i + 1);
});

const isActivePlay = computed(
  () =>
    props.status === RoomStatus.Buffering ||
    props.status === RoomStatus.Playing ||
    props.status === RoomStatus.Paused,
);

function handleSearchInput(): void {
  if (searchTimer !== null) {
    clearTimeout(searchTimer);
  }
  searchTimer = setTimeout(() => {
    searchTimer = null;
    emit('search', searchQuery.value);
  }, 180);
}

const confirmingKickPlayerId = ref<string | null>(null);

function openScoreEditor(player: ModerationPlayerDto): void {
  if (editingPlayerId.value === player.playerId) {
    closeScoreEditor();
    return;
  }
  confirmingKickPlayerId.value = null;
  editingPlayerId.value = player.playerId;
  editRoundNumber.value = Math.max(1, props.roster?.currentGameRoundNumber ?? 1);
  if (!Number.isFinite(editAmount.value) || editAmount.value <= 0) {
    editAmount.value = 100;
  }
}

function closeScoreEditor(): void {
  editingPlayerId.value = null;
}

function submitScoreAdjustment(playerId: string, sign: 1 | -1): void {
  const magnitude = Math.abs(Math.round(Number(editAmount.value)));
  if (!Number.isFinite(magnitude) || magnitude <= 0 || props.busy) {
    return;
  }
  emit('adjust-score', playerId, editRoundNumber.value, sign * magnitude, null);
}

function startKickConfirm(playerId: string): void {
  editingPlayerId.value = null;
  confirmingKickPlayerId.value = playerId;
}

function cancelKickConfirm(): void {
  confirmingKickPlayerId.value = null;
}

function confirmKick(playerId: string): void {
  if (props.busy) {
    return;
  }
  confirmingKickPlayerId.value = null;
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
</script>

<template>
  <section class="ms-card p-4 d-flex flex-column gap-3">
    <div class="d-flex justify-content-between align-items-center flex-wrap gap-2">
      <div>
        <h2 class="h5 fw-bold mb-1">Players &amp; Live Moderation</h2>
        <div class="small text-secondary">
          Search players, adjust round scores (
          {{
            roster?.scoringMode === ScoringMode.Relative
              ? 'Relative 1,000-pt rollup recomputes live'
              : 'Absolute totals recompute live'
          }}
          ), or remove disruptive players from the room.
        </div>
      </div>
      <button
        type="button"
        class="btn btn-sm ms-btn-ghost"
        :disabled="loading || busy"
        @click="emit('refresh', roster?.page ?? 1)"
      >
        {{ loading ? 'Refreshing...' : 'Refresh Roster' }}
      </button>
    </div>

    <div class="d-flex align-items-center justify-content-between flex-wrap gap-2">
      <input
        v-model="searchQuery"
        type="search"
        class="form-control form-control-sm bg-dark text-light border-secondary"
        style="max-width: 22rem"
        placeholder="Search players by display name..."
        aria-label="Search players by display name"
        @input="handleSearchInput"
      />
      <span v-if="roster" class="small text-secondary font-monospace">
        {{ roster.totalCount }} player{{ roster.totalCount === 1 ? '' : 's' }}
      </span>
    </div>

    <div v-if="errorMessage" class="alert alert-danger py-2 small mb-0">
      {{ errorMessage }}
    </div>

    <div v-if="loading && !roster" class="text-secondary small py-4 text-center">
      Loading player roster...
    </div>

    <div v-else-if="!roster || roster.players.length === 0" class="text-secondary small py-3">
      {{ searchQuery.trim() ? 'No players match your search.' : 'No players have joined this room yet.' }}
    </div>

    <div v-else class="d-flex flex-column gap-2">
      <div
        v-for="player in roster.players"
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
                :disabled="busy || availableRounds.length === 0"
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
                  :disabled="busy"
                  @click="confirmKick(player.playerId)"
                >
                  Confirm Kick
                </button>
                <button
                  type="button"
                  class="btn btn-sm ms-btn-ghost py-0 px-2"
                  :disabled="busy"
                  @click="cancelKickConfirm"
                >
                  Cancel
                </button>
              </template>
              <button
                v-else
                type="button"
                class="btn btn-sm ms-btn-ghost text-danger py-0 px-2"
                :disabled="busy"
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
            :disabled="busy"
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
            :disabled="busy"
          />

          <button
            type="button"
            class="btn btn-sm ms-btn-ghost fw-bold px-3"
            :disabled="busy || !editAmount || editAmount <= 0"
            :aria-label="`Subtract points from ${player.displayName}`"
            @click="submitScoreAdjustment(player.playerId, -1)"
          >
            &minus;
          </button>

          <button
            type="button"
            class="btn btn-sm ms-btn-ghost fw-bold px-3"
            :disabled="busy || !editAmount || editAmount <= 0"
            :aria-label="`Add points to ${player.displayName}`"
            @click="submitScoreAdjustment(player.playerId, 1)"
          >
            +
          </button>
        </div>
      </div>

      <!-- Pagination -->
      <div
        v-if="roster.totalPages > 1"
        class="d-flex justify-content-between align-items-center pt-2"
      >
        <span class="small text-secondary font-monospace">
          Page {{ roster.page }} of {{ roster.totalPages }}
        </span>
        <div class="d-flex gap-2">
          <button
            type="button"
            class="btn btn-sm ms-btn-ghost"
            :disabled="loading || busy || roster.page <= 1"
            @click="emit('page-change', roster.page - 1)"
          >
            Previous
          </button>
          <button
            type="button"
            class="btn btn-sm ms-btn-ghost"
            :disabled="loading || busy || roster.page >= roster.totalPages"
            @click="emit('page-change', roster.page + 1)"
          >
            Next
          </button>
        </div>
      </div>
    </div>
  </section>
</template>
