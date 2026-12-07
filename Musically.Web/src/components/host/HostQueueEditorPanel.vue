<script setup lang="ts">
import { ref } from 'vue';
import type {
  MusicProviderType,
  PlaylistTrackOptionDto,
  QueuedSongSlotDto,
  RoomQueueDto,
  RoundQueueGroupDto,
  SpotifyPlaylistSummary,
} from '@/types/game';
import { MAX_SONGS_PER_ROUND } from '@/utils/maskUtils';

const props = defineProps<{
  queue: RoomQueueDto | null;
  loading: boolean;
  busy: boolean;
  errorMessage: string | null;
  spotifyConnected: boolean;
  spotifyPlaylists: SpotifyPlaylistSummary[];
  searchRoundTracks: (
    gameRoundNumber: number,
    query: string,
    limit?: number,
  ) => Promise<PlaylistTrackOptionDto[]>;
}>();

const emit = defineEmits<{
  refresh: [];
  'move-song': [gameRoundNumber: number, fromSongNumber: number, toSongNumber: number];
  'replace-song': [gameRoundNumber: number, songNumber: number, replacementTrackId: string];
  'add-song': [gameRoundNumber: number, trackId: string];
  'remove-song': [gameRoundNumber: number, songNumber: number];
  'set-song-count': [gameRoundNumber: number, targetSongCount: number];
  'shuffle-round': [gameRoundNumber: number];
  'change-playlist': [
    gameRoundNumber: number,
    providerType: MusicProviderType,
    externalPlaylistId: string | null,
    playlistName: string | null,
  ];
}>();

interface DragSlotRef {
  gameRoundNumber: number;
  songNumber: number;
}

interface PickerTarget {
  mode: 'swap' | 'add';
  gameRoundNumber: number;
  songNumber?: number;
}

const draggingSlot = ref<DragSlotRef | null>(null);
const dropTarget = ref<DragSlotRef | null>(null);
const activePicker = ref<PickerTarget | null>(null);
const pickerQuery = ref('');
const pickerResults = ref<PlaylistTrackOptionDto[]>([]);
const pickerLoading = ref(false);
let searchTimer: ReturnType<typeof setTimeout> | null = null;

function isSlotLocked(slot: QueuedSongSlotDto): boolean {
  return slot.status !== 'upcoming';
}

function getUpcomingSlots(round: RoundQueueGroupDto): QueuedSongSlotDto[] {
  return round.songs.filter((s) => s.status === 'upcoming');
}

function getAdjacentUpcomingSongNumber(
  round: RoundQueueGroupDto,
  songNumber: number,
  offset: -1 | 1,
): number | null {
  const upcoming = getUpcomingSlots(round);
  const idx = upcoming.findIndex((s) => s.songNumber === songNumber);
  if (idx < 0) {
    return null;
  }
  const target = upcoming[idx + offset];
  return target ? target.songNumber : null;
}

function handleMoveByOffset(
  round: RoundQueueGroupDto,
  songNumber: number,
  offset: -1 | 1,
): void {
  const targetSongNumber = getAdjacentUpcomingSongNumber(round, songNumber, offset);
  if (targetSongNumber !== null) {
    emit('move-song', round.gameRoundNumber, songNumber, targetSongNumber);
  }
}

function handleDragStart(
  event: DragEvent,
  gameRoundNumber: number,
  slot: QueuedSongSlotDto,
): void {
  if (isSlotLocked(slot) || props.busy) {
    event.preventDefault();
    return;
  }
  draggingSlot.value = { gameRoundNumber, songNumber: slot.songNumber };
  if (event.dataTransfer) {
    event.dataTransfer.effectAllowed = 'move';
    event.dataTransfer.setData(
      'application/json',
      JSON.stringify({ gameRoundNumber, songNumber: slot.songNumber }),
    );
  }
}

function handleDragOver(
  event: DragEvent,
  gameRoundNumber: number,
  slot: QueuedSongSlotDto,
): void {
  if (!draggingSlot.value || isSlotLocked(slot)) {
    return;
  }
  // Strictly within-round drag only: ignore drops across different rounds
  if (draggingSlot.value.gameRoundNumber !== gameRoundNumber) {
    return;
  }
  event.preventDefault();
  if (event.dataTransfer) {
    event.dataTransfer.dropEffect = 'move';
  }
  dropTarget.value = { gameRoundNumber, songNumber: slot.songNumber };
}

function handleDragLeave(gameRoundNumber: number, songNumber: number): void {
  if (
    dropTarget.value?.gameRoundNumber === gameRoundNumber &&
    dropTarget.value?.songNumber === songNumber
  ) {
    dropTarget.value = null;
  }
}

function handleDrop(
  event: DragEvent,
  gameRoundNumber: number,
  targetSlot: QueuedSongSlotDto,
): void {
  event.preventDefault();
  const source = draggingSlot.value;
  draggingSlot.value = null;
  dropTarget.value = null;

  if (!source || isSlotLocked(targetSlot)) {
    return;
  }
  if (source.gameRoundNumber !== gameRoundNumber || source.songNumber === targetSlot.songNumber) {
    return;
  }

  emit('move-song', gameRoundNumber, source.songNumber, targetSlot.songNumber);
}

function handleDragEnd(): void {
  draggingSlot.value = null;
  dropTarget.value = null;
}

function isDropTarget(gameRoundNumber: number, songNumber: number): boolean {
  return (
    dropTarget.value?.gameRoundNumber === gameRoundNumber &&
    dropTarget.value?.songNumber === songNumber &&
    draggingSlot.value?.songNumber !== songNumber
  );
}

async function runPickerSearch(gameRoundNumber: number, query: string): Promise<void> {
  pickerLoading.value = true;
  try {
    const results = await props.searchRoundTracks(gameRoundNumber, query, 25);
    pickerResults.value = results.filter((opt) => !opt.alreadyQueuedInRound);
  } finally {
    pickerLoading.value = false;
  }
}

function openSwapPicker(gameRoundNumber: number, songNumber: number): void {
  if (
    activePicker.value?.mode === 'swap' &&
    activePicker.value.gameRoundNumber === gameRoundNumber &&
    activePicker.value.songNumber === songNumber
  ) {
    closePicker();
    return;
  }
  activePicker.value = { mode: 'swap', gameRoundNumber, songNumber };
  pickerQuery.value = '';
  pickerResults.value = [];
  void runPickerSearch(gameRoundNumber, '');
}

function openAddPicker(gameRoundNumber: number): void {
  if (
    activePicker.value?.mode === 'add' &&
    activePicker.value.gameRoundNumber === gameRoundNumber
  ) {
    closePicker();
    return;
  }
  activePicker.value = { mode: 'add', gameRoundNumber };
  pickerQuery.value = '';
  pickerResults.value = [];
  void runPickerSearch(gameRoundNumber, '');
}

function closePicker(): void {
  if (searchTimer !== null) {
    clearTimeout(searchTimer);
    searchTimer = null;
  }
  activePicker.value = null;
  pickerQuery.value = '';
  pickerResults.value = [];
}

function handlePickerQueryInput(): void {
  const target = activePicker.value;
  if (!target) {
    return;
  }
  if (searchTimer !== null) {
    clearTimeout(searchTimer);
  }
  searchTimer = setTimeout(() => {
    searchTimer = null;
    if (activePicker.value?.gameRoundNumber === target.gameRoundNumber) {
      void runPickerSearch(target.gameRoundNumber, pickerQuery.value);
    }
  }, 180);
}

function selectPickerTrack(track: PlaylistTrackOptionDto): void {
  const target = activePicker.value;
  if (!target || props.busy) {
    return;
  }
  if (target.mode === 'swap' && target.songNumber !== undefined) {
    emit('replace-song', target.gameRoundNumber, target.songNumber, track.trackId);
  } else if (target.mode === 'add') {
    emit('add-song', target.gameRoundNumber, track.trackId);
  }
  closePicker();
}

function handleRemoveSong(gameRoundNumber: number, songNumber: number): void {
  if (
    activePicker.value?.mode === 'swap' &&
    activePicker.value.gameRoundNumber === gameRoundNumber &&
    activePicker.value.songNumber === songNumber
  ) {
    closePicker();
  }
  emit('remove-song', gameRoundNumber, songNumber);
}

function getSongCountOptions(round: RoundQueueGroupDto): number[] {
  const lockedCount = round.songs.filter((s) => s.status !== 'upcoming').length;
  const minCount = Math.max(1, lockedCount);
  const poolSize = round.songs.length + Math.max(0, round.remainingPoolTracksCount);
  const maxCount = Math.min(MAX_SONGS_PER_ROUND, Math.max(round.effectiveSongsCount, poolSize));
  const options: number[] = [];
  for (let n = minCount; n <= maxCount; n += 1) {
    options.push(n);
  }
  return options;
}

function canShuffleRound(round: RoundQueueGroupDto): boolean {
  if (round.isCompleted) {
    return false;
  }
  const upcomingCount = getUpcomingSlots(round).length;
  if (upcomingCount <= 0) {
    return false;
  }
  return upcomingCount > 1 || round.remainingPoolTracksCount > 0;
}

function handleSongCountChange(round: RoundQueueGroupDto, event: Event): void {
  const nextCount = Number((event.target as HTMLSelectElement).value);
  if (Number.isFinite(nextCount) && nextCount !== round.effectiveSongsCount) {
    closePicker();
    emit('set-song-count', round.gameRoundNumber, nextCount);
  }
}

function handleShuffleRound(round: RoundQueueGroupDto): void {
  if (!canShuffleRound(round) || props.busy) {
    return;
  }
  closePicker();
  emit('shuffle-round', round.gameRoundNumber);
}

function playlistSelectValue(round: RoundQueueGroupDto): string {
  if (round.providerType === 'spotify' && round.externalPlaylistId) {
    return `spotify:${round.externalPlaylistId}`;
  }
  return 'local:';
}

function handlePlaylistChange(round: RoundQueueGroupDto, event: Event): void {
  const raw = (event.target as HTMLSelectElement).value;
  if (raw.startsWith('spotify:')) {
    const playlistId = raw.slice('spotify:'.length);
    const matched = props.spotifyPlaylists.find((p) => p.id === playlistId);
    emit(
      'change-playlist',
      round.gameRoundNumber,
      'spotify',
      playlistId,
      matched?.name ?? null,
    );
    return;
  }

  emit('change-playlist', round.gameRoundNumber, 'local', null, 'Built-in Demo Pack');
}

function roundStatusLabel(round: RoundQueueGroupDto): string {
  if (round.isCompleted) {
    return 'Completed';
  }
  if (round.isStarted) {
    return 'In Progress';
  }
  return 'Unstarted';
}

function slotStatusLabel(slot: QueuedSongSlotDto): string {
  if (slot.status === 'playing') {
    return 'Now Playing';
  }
  if (slot.status === 'played') {
    return 'Played';
  }
  return 'Upcoming';
}
</script>

<template>
  <section class="ms-card p-4 d-flex flex-column gap-3">
    <div class="d-flex justify-content-between align-items-center flex-wrap gap-2">
      <div>
        <h2 class="h5 fw-bold mb-1">Upcoming Song Queue</h2>
        <div class="small text-secondary">
          Drag or use arrows to reorder upcoming songs within each round. Played and active songs
          are locked.
        </div>
      </div>
      <button
        type="button"
        class="btn btn-sm ms-btn-ghost"
        :disabled="loading || busy"
        @click="emit('refresh')"
      >
        {{ loading ? 'Refreshing...' : 'Refresh Queue' }}
      </button>
    </div>

    <div v-if="errorMessage" class="alert alert-danger py-2 small mb-0">
      {{ errorMessage }}
    </div>

    <div v-if="loading && !queue" class="text-secondary small py-4 text-center">
      Loading room song queue...
    </div>

    <div v-else-if="!queue || queue.rounds.length === 0" class="text-secondary small py-3">
      No pre-materialized round queues are configured for this room.
    </div>

    <div v-else class="d-flex flex-column gap-3">
      <div
        v-for="round in queue.rounds"
        :key="round.gameRoundNumber"
        class="ms-subcard p-3 d-flex flex-column gap-2"
      >
        <!-- Round Header -->
        <div class="d-flex justify-content-between align-items-center flex-wrap gap-2 pb-2 border-bottom border-secondary-subtle">
          <div class="d-flex align-items-center flex-wrap gap-2">
            <span class="fw-bold text-light">Round {{ round.gameRoundNumber }}</span>
            <span class="text-secondary small">&middot;</span>
            <span class="small text-light">
              {{
                round.playlistName ||
                (round.providerType === 'local' ? 'Built-in Demo Pack' : 'Spotify Playlist')
              }}
            </span>
            <span class="text-secondary small">&middot;</span>
            <span class="small text-secondary font-monospace">
              {{ round.effectiveSongsCount }} song{{ round.effectiveSongsCount === 1 ? '' : 's' }}
            </span>
            <span class="text-secondary small">&middot;</span>
            <span
              class="small"
              :class="
                round.isCompleted
                  ? 'text-secondary'
                  : round.isStarted
                    ? 'text-warning'
                    : 'text-info'
              "
            >
              {{ roundStatusLabel(round) }}
            </span>
          </div>

          <!-- Round Header Controls: Song Count, Shuffle, and Unstarted Playlist Switcher -->
          <div v-if="!round.isCompleted" class="d-flex align-items-center flex-wrap gap-2">
            <div class="d-flex align-items-center gap-1">
              <label
                :for="`queue-count-r${round.gameRoundNumber}`"
                class="small text-secondary mb-0"
              >
                Songs
              </label>
              <select
                :id="`queue-count-r${round.gameRoundNumber}`"
                class="form-select form-select-sm bg-dark text-light border-secondary font-monospace"
                style="width: auto"
                :value="round.effectiveSongsCount"
                :disabled="busy || getSongCountOptions(round).length <= 1"
                :aria-label="`Song count for Round ${round.gameRoundNumber}`"
                @change="handleSongCountChange(round, $event)"
              >
                <option v-for="count in getSongCountOptions(round)" :key="count" :value="count">
                  {{ count }}
                </option>
              </select>
            </div>

            <button
              type="button"
              class="btn btn-sm ms-btn-ghost py-1 px-2"
              :disabled="busy || !canShuffleRound(round)"
              :title="`Shuffle new songs from Round ${round.gameRoundNumber}'s playlist`"
              :aria-label="`Shuffle songs in Round ${round.gameRoundNumber}`"
              @click="handleShuffleRound(round)"
            >
              <i class="bi bi-shuffle"></i>
            </button>

            <div
              v-if="!round.isStarted"
              class="d-flex align-items-center gap-1"
            >
              <label
                :for="`queue-playlist-r${round.gameRoundNumber}`"
                class="small text-secondary mb-0"
              >
                Playlist
              </label>
              <select
                :id="`queue-playlist-r${round.gameRoundNumber}`"
                class="form-select form-select-sm bg-dark text-light border-secondary"
                style="width: auto; max-width: 16rem"
                :value="playlistSelectValue(round)"
                :disabled="busy"
                @change="handlePlaylistChange(round, $event)"
              >
                <option value="local:">Built-in Demo Pack</option>
                <optgroup
                  v-if="spotifyConnected && spotifyPlaylists.length > 0"
                  label="Spotify Playlists"
                >
                  <option
                    v-for="pl in spotifyPlaylists"
                    :key="pl.id"
                    :value="`spotify:${pl.id}`"
                  >
                    {{ pl.name }} ({{ pl.trackCount }})
                  </option>
                </optgroup>
              </select>
            </div>
          </div>
        </div>

        <!-- Song Rows -->
        <div v-if="round.songs.length === 0" class="small text-secondary py-2">
          No songs queued for this round.
        </div>

        <div v-else class="d-flex flex-column gap-1">
          <div
            v-for="slot in round.songs"
            :key="`${round.gameRoundNumber}-${slot.songNumber}-${slot.trackId}`"
            class="ms-queue-row"
            :class="{
              'ms-queue-row--locked': isSlotLocked(slot),
              'ms-queue-row--playing': slot.status === 'playing',
              'ms-queue-row--drop-target': isDropTarget(round.gameRoundNumber, slot.songNumber),
            }"
            :draggable="!isSlotLocked(slot) && !busy"
            @dragstart="handleDragStart($event, round.gameRoundNumber, slot)"
            @dragover="handleDragOver($event, round.gameRoundNumber, slot)"
            @dragleave="handleDragLeave(round.gameRoundNumber, slot.songNumber)"
            @drop="handleDrop($event, round.gameRoundNumber, slot)"
            @dragend="handleDragEnd"
          >
            <div class="d-flex align-items-center justify-content-between gap-2 flex-wrap">
              <div class="d-flex align-items-center gap-2 min-w-0 flex-grow-1">
                <span
                  class="text-secondary flex-shrink-0"
                  style="width: 1.25rem; text-align: center"
                  :title="isSlotLocked(slot) ? 'Locked' : 'Drag to reorder within round'"
                >
                  <i v-if="isSlotLocked(slot)" class="bi bi-lock-fill small"></i>
                  <i v-else class="bi bi-grip-vertical"></i>
                </span>
                <span class="small font-monospace text-secondary flex-shrink-0" style="width: 1.75rem">
                  #{{ slot.songNumber }}
                </span>
                <img
                  v-if="slot.albumArtUrl"
                  :src="slot.albumArtUrl"
                  :alt="slot.cleanTitle"
                  class="ms-queue-thumb flex-shrink-0"
                />
                <div class="min-w-0">
                  <div class="fw-semibold text-light text-truncate small">{{ slot.cleanTitle }}</div>
                  <div class="text-secondary text-truncate" style="font-size: 0.78rem">
                    {{ slot.artistName }}
                  </div>
                </div>
              </div>

              <div class="d-flex align-items-center gap-1 flex-shrink-0">
                <span
                  v-if="isSlotLocked(slot)"
                  class="small me-1"
                  :class="slot.status === 'playing' ? 'text-warning fw-semibold' : 'text-secondary'"
                >
                  {{ slotStatusLabel(slot) }}
                </span>

                <template v-else>
                  <button
                    type="button"
                    class="btn btn-sm ms-btn-ghost py-0 px-2"
                    :disabled="
                      busy || getAdjacentUpcomingSongNumber(round, slot.songNumber, -1) === null
                    "
                    :aria-label="`Move song ${slot.songNumber} up in Round ${round.gameRoundNumber}`"
                    title="Move up"
                    @click="handleMoveByOffset(round, slot.songNumber, -1)"
                  >
                    &uarr;
                  </button>
                  <button
                    type="button"
                    class="btn btn-sm ms-btn-ghost py-0 px-2"
                    :disabled="
                      busy || getAdjacentUpcomingSongNumber(round, slot.songNumber, 1) === null
                    "
                    :aria-label="`Move song ${slot.songNumber} down in Round ${round.gameRoundNumber}`"
                    title="Move down"
                    @click="handleMoveByOffset(round, slot.songNumber, 1)"
                  >
                    &darr;
                  </button>
                  <button
                    type="button"
                    class="btn btn-sm ms-btn-ghost py-0 px-2"
                    :disabled="busy || round.remainingPoolTracksCount <= 0"
                    :title="
                      round.remainingPoolTracksCount <= 0
                        ? 'No unused songs left in this round\'s playlist'
                        : 'Swap with another song from this round\'s playlist'
                    "
                    @click="openSwapPicker(round.gameRoundNumber, slot.songNumber)"
                  >
                    {{
                      activePicker?.mode === 'swap' &&
                      activePicker.gameRoundNumber === round.gameRoundNumber &&
                      activePicker.songNumber === slot.songNumber
                        ? 'Close'
                        : 'Swap'
                    }}
                  </button>
                  <button
                    type="button"
                    class="btn btn-sm ms-btn-ghost text-danger py-0 px-2"
                    :disabled="busy || round.songs.length <= 1"
                    :title="
                      round.songs.length <= 1
                        ? 'Each round must keep at least 1 song'
                        : `Remove song ${slot.songNumber} from Round ${round.gameRoundNumber}`
                    "
                    :aria-label="`Remove song ${slot.songNumber} from Round ${round.gameRoundNumber}`"
                    @click="handleRemoveSong(round.gameRoundNumber, slot.songNumber)"
                  >
                    <i class="bi bi-trash3" aria-hidden="true"></i>
                  </button>
                </template>
              </div>
            </div>

            <!-- Inline Swap Picker -->
            <div
              v-if="
                activePicker?.mode === 'swap' &&
                activePicker.gameRoundNumber === round.gameRoundNumber &&
                activePicker.songNumber === slot.songNumber
              "
              class="mt-2 pt-2 border-top border-secondary-subtle"
            >
              <div class="d-flex gap-2 mb-2">
                <input
                  v-model="pickerQuery"
                  type="search"
                  class="form-control form-control-sm bg-dark text-light border-secondary"
                  placeholder="Search tracks in this round's playlist to swap..."
                  @input="handlePickerQueryInput"
                />
                <button type="button" class="btn btn-sm ms-btn-ghost" @click="closePicker">
                  Cancel
                </button>
              </div>
              <div v-if="pickerLoading" class="small text-secondary py-1">Searching playlist...</div>
              <div v-else-if="pickerResults.length === 0" class="small text-secondary py-1">
                No unused tracks remaining in this round's playlist.
              </div>
              <div v-else class="ms-picker-results d-flex flex-column gap-1">
                <button
                  v-for="option in pickerResults"
                  :key="option.trackId"
                  type="button"
                  class="ms-picker-option"
                  :disabled="busy"
                  @click="selectPickerTrack(option)"
                >
                  <span class="min-w-0 text-truncate">
                    <span class="fw-semibold text-light">{{ option.cleanTitle }}</span>
                    <span class="text-secondary"> &mdash; {{ option.artistName }}</span>
                  </span>
                  <span class="small text-secondary flex-shrink-0">Swap in</span>
                </button>
              </div>
            </div>
          </div>
        </div>

        <!-- Round Footer: Add Song from Round's Playlist -->
        <div
          v-if="!round.isCompleted"
          class="pt-2 border-top border-secondary-subtle d-flex flex-column gap-2"
        >
          <div class="d-flex justify-content-between align-items-center flex-wrap gap-2">
            <button
              type="button"
              class="btn btn-sm ms-btn-ghost"
              :disabled="
                busy ||
                round.effectiveSongsCount >= MAX_SONGS_PER_ROUND ||
                round.remainingPoolTracksCount <= 0
              "
              @click="openAddPicker(round.gameRoundNumber)"
            >
              {{
                activePicker?.mode === 'add' &&
                activePicker.gameRoundNumber === round.gameRoundNumber
                  ? 'Close Add Song'
                  : `+ Add Song to Round ${round.gameRoundNumber}`
              }}
            </button>
            <span
              v-if="round.remainingPoolTracksCount <= 0"
              class="small text-secondary"
            >
              All songs from this playlist are already in this round.
            </span>
            <span
              v-else-if="round.effectiveSongsCount >= MAX_SONGS_PER_ROUND"
              class="small text-secondary"
            >
              Maximum {{ MAX_SONGS_PER_ROUND }} songs per round reached.
            </span>
          </div>

          <div
            v-if="
              activePicker?.mode === 'add' &&
              activePicker.gameRoundNumber === round.gameRoundNumber &&
              round.remainingPoolTracksCount > 0
            "
            class="ms-card p-2"
          >
            <div class="d-flex gap-2 mb-2">
              <input
                v-model="pickerQuery"
                type="search"
                class="form-control form-control-sm bg-dark text-light border-secondary"
                placeholder="Search unused tracks in this round's playlist..."
                @input="handlePickerQueryInput"
              />
              <button type="button" class="btn btn-sm ms-btn-ghost" @click="closePicker">
                Cancel
              </button>
            </div>
            <div v-if="pickerLoading" class="small text-secondary py-1">Searching playlist...</div>
            <div v-else-if="pickerResults.length === 0" class="small text-secondary py-1">
              No unused tracks remaining in this round's playlist.
            </div>
            <div v-else class="ms-picker-results d-flex flex-column gap-1">
              <button
                v-for="option in pickerResults"
                :key="option.trackId"
                type="button"
                class="ms-picker-option"
                :disabled="busy"
                @click="selectPickerTrack(option)"
              >
                <span class="min-w-0 text-truncate">
                  <span class="fw-semibold text-light">{{ option.cleanTitle }}</span>
                  <span class="text-secondary"> &mdash; {{ option.artistName }}</span>
                </span>
                <span class="small text-warning flex-shrink-0">+ Add</span>
              </button>
            </div>
          </div>
        </div>
      </div>
    </div>
  </section>
</template>
