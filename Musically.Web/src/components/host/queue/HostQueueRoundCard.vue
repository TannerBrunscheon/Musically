<script setup lang="ts">
import { GripVertical, Lock, Shuffle, Trash2 } from '@lucide/vue';
import HostQueueTrackPickerModal from '@/components/host/queue/HostQueueTrackPickerModal.vue';
import RoundThemeGearDropdown from '@/components/host/queue/RoundThemeGearDropdown.vue';
import type {
  MusicProviderType,
  PlaylistTrackOptionDto,
  QueuedSongSlotDto,
  RoundQueueGroupDto,
  RoundThemeConfigDto,
  SpotifyPlaylistSummary,
} from '@/types/game';
import { MAX_SONGS_PER_ROUND } from '@/utils/maskUtils';
import {
  DEFAULT_SONG_DURATION_SECONDS,
  SONG_DURATION_PRESET_SECONDS,
} from '@/utils/gameRulePresets';

export interface ActivePickerState {
  mode: 'swap' | 'add';
  gameRoundNumber: number;
  songNumber?: number;
}

const props = defineProps<{
  round: RoundQueueGroupDto;
  busy: boolean;
  spotifyConnected: boolean;
  spotifyPlaylists: SpotifyPlaylistSummary[];
  activePicker: ActivePickerState | null;
  pickerQuery: string;
  pickerResults: PlaylistTrackOptionDto[];
  pickerLoading: boolean;
  canRemoveRound?: boolean;
  inlineMode?: boolean;
  rafflesEnabled?: boolean;
  defaultSongDurationSeconds?: number;
  isSlotLocked: (slot: QueuedSongSlotDto) => boolean;
  isDropTarget: (gameRoundNumber: number, songNumber: number) => boolean;
}>();

const emit = defineEmits<{
  'move-song': [gameRoundNumber: number, fromSongNumber: number, toSongNumber: number];
  'remove-song': [gameRoundNumber: number, songNumber: number];
  'set-song-count': [gameRoundNumber: number, targetSongCount: number];
  'shuffle-round': [gameRoundNumber: number];
  'change-playlist': [
    gameRoundNumber: number,
    providerType: MusicProviderType,
    externalPlaylistId: string | null,
    playlistName: string | null,
  ];
  'remove-round': [gameRoundNumber: number];
  'update-theme-config': [gameRoundNumber: number, config: RoundThemeConfigDto];
  'update-song-duration': [gameRoundNumber: number, songDurationSecondsOverride: number | null];
  'open-swap-picker': [gameRoundNumber: number, songNumber: number];
  'open-add-picker': [gameRoundNumber: number];
  'close-picker': [];
  'update:pickerQuery': [value: string];
  'select-picker-track': [track: PlaylistTrackOptionDto];
  'drag-start': [event: DragEvent, gameRoundNumber: number, slot: QueuedSongSlotDto];
  'drag-over': [event: DragEvent, gameRoundNumber: number, slot: QueuedSongSlotDto];
  'drag-leave': [gameRoundNumber: number, songNumber: number];
  drop: [event: DragEvent, gameRoundNumber: number, slot: QueuedSongSlotDto];
  'drag-end': [];
}>();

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
    emit('close-picker');
    emit('set-song-count', round.gameRoundNumber, nextCount);
  }
}

function handleShuffleRound(round: RoundQueueGroupDto): void {
  if (!canShuffleRound(round) || props.busy) {
    return;
  }
  emit('close-picker');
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
  <div class="ms-subcard p-3 flex flex-col gap-2">
    <!-- Round Header -->
    <div class="flex justify-between items-center flex-wrap gap-2 pb-2 border-b border-white/10">
      <div class="flex items-center flex-wrap gap-2">
        <span class="font-bold text-ink">Round {{ round.gameRoundNumber }}</span>
        <span class="text-ink-muted text-xs">&middot;</span>
        <span class="text-xs text-ink">
          {{
            round.playlistName ||
            (round.providerType === 'local' ? 'Built-in Demo Pack' : 'Spotify Playlist')
          }}
        </span>
        <span class="text-ink-muted text-xs">&middot;</span>
        <span class="text-xs text-ink-muted font-mono">
          {{ round.effectiveSongsCount }} song{{ round.effectiveSongsCount === 1 ? '' : 's' }}
        </span>
        <span class="text-ink-muted text-xs">&middot;</span>
        <span
          class="text-xs"
          :class="
            round.isCompleted
              ? 'text-ink-muted'
              : round.isStarted
                ? 'text-accent'
                : 'text-info'
          "
        >
          {{ roundStatusLabel(round) }}
        </span>
      </div>

      <!-- Round Header Controls: Gear Dropdown (full tab) or compact inline controls (#57) -->
      <div v-if="!round.isCompleted" class="flex items-center flex-wrap gap-2">
        <RoundThemeGearDropdown
          v-if="!inlineMode"
          :game-round-number="round.gameRoundNumber"
          :playlist-name="round.playlistName"
          :is-theme-round="round.isThemeRound ?? false"
          :secret-theme-answer="round.secretThemeAnswer ?? null"
          :reveal-timing-override="round.themeRevealTimingOverride ?? null"
          :reward-type-override="round.themeRewardTypeOverride ?? null"
          :raffles-enabled="rafflesEnabled !== false"
          :theme-locked="round.isStarted || round.isCompleted"
          :disabled="busy"
          @update-theme-config="(r, cfg) => emit('update-theme-config', r, cfg)"
        >
          <template #round-controls="{ close }">
            <div class="flex flex-col gap-2">
              <div v-if="!round.isStarted">
                <label
                  :for="`queue-playlist-r${round.gameRoundNumber}`"
                  class="text-xs text-ink-muted block mb-1"
                >
                  Playlist
                </label>
                <select
                  :id="`queue-playlist-r${round.gameRoundNumber}`"
                  class="ms-select ms-select-sm"
                  :value="playlistSelectValue(round)"
                  :disabled="busy"
                  @change="handlePlaylistChange(round, $event)"
                >
                  <option value="local:">Built-in Demo Pack</option>
                  <optgroup
                    v-if="spotifyConnected && spotifyPlaylists.length > 0"
                    label="Spotify Playlists"
                  >
                    <option v-for="pl in spotifyPlaylists" :key="pl.id" :value="`spotify:${pl.id}`">
                      {{ pl.name }} ({{ pl.trackCount }})
                    </option>
                  </optgroup>
                </select>
              </div>

              <div class="flex items-end gap-2">
                <div class="flex-1">
                  <label :for="`queue-count-r${round.gameRoundNumber}`" class="text-xs text-ink-muted block mb-1">
                    Songs
                  </label>
                  <select
                    :id="`queue-count-r${round.gameRoundNumber}`"
                    class="ms-select ms-select-sm font-mono"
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
                  class="ms-btn ms-btn-sm ms-btn-ghost py-1 px-2"
                  :disabled="busy || !canShuffleRound(round)"
                  :title="`Shuffle new songs from Round ${round.gameRoundNumber}'s playlist`"
                  :aria-label="`Shuffle songs in Round ${round.gameRoundNumber}`"
                  @click="
                    handleShuffleRound(round);
                    close();
                  "
                >
                  <Shuffle :size="13" aria-hidden="true" />
                  <span>Shuffle</span>
                </button>
              </div>

              <div>
                <label
                  :for="`queue-duration-r${round.gameRoundNumber}`"
                  class="text-xs text-ink-muted block mb-1"
                >
                  Song Duration
                </label>
                <select
                  :id="`queue-duration-r${round.gameRoundNumber}`"
                  class="ms-select ms-select-sm font-mono"
                  :value="round.songDurationSecondsOverride ?? ''"
                  :disabled="busy || round.isStarted || round.isCompleted"
                  :aria-label="`Song duration for Round ${round.gameRoundNumber}`"
                  :data-testid="`round-duration-select-${round.gameRoundNumber}`"
                  @change="
                    emit(
                      'update-song-duration',
                      round.gameRoundNumber,
                      ($event.target as HTMLSelectElement).value === ''
                        ? null
                        : Number(($event.target as HTMLSelectElement).value),
                    )
                  "
                >
                  <option value="">
                    Default ({{ defaultSongDurationSeconds ?? DEFAULT_SONG_DURATION_SECONDS }}s)
                  </option>
                  <option v-for="sec in SONG_DURATION_PRESET_SECONDS" :key="sec" :value="sec">
                    {{ sec }}s
                  </option>
                  <option :value="90">90s</option>
                </select>
              </div>
            </div>
          </template>

          <template v-if="!round.isStarted && canRemoveRound" #footer-actions="{ close }">
            <hr class="border-white/10 my-1" />
            <button
              type="button"
              class="ms-btn ms-btn-sm ms-btn-outline-danger w-full py-1 px-2"
              :disabled="busy"
              :aria-label="`Remove Round ${round.gameRoundNumber}`"
              :data-testid="`remove-round-${round.gameRoundNumber}`"
              @click="
                emit('remove-round', round.gameRoundNumber);
                close();
              "
            >
              <Trash2 :size="13" aria-hidden="true" />
              <span>Remove Round</span>
            </button>
          </template>
        </RoundThemeGearDropdown>

        <template v-else>
          <div class="flex items-center gap-1">
            <label :for="`queue-count-r${round.gameRoundNumber}`" class="text-xs text-ink-muted mb-0">
              Songs
            </label>
            <select
              :id="`queue-count-r${round.gameRoundNumber}`"
              class="ms-select ms-select-sm font-mono w-auto"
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
            class="ms-btn ms-btn-sm ms-btn-ghost py-1 px-2"
            :disabled="busy || !canShuffleRound(round)"
            :title="`Shuffle new songs from Round ${round.gameRoundNumber}'s playlist`"
            :aria-label="`Shuffle songs in Round ${round.gameRoundNumber}`"
            @click="handleShuffleRound(round)"
          >
            <Shuffle :size="13" aria-hidden="true" />
          </button>
        </template>
      </div>
    </div>

    <!-- Song Rows -->
    <div v-if="round.songs.length === 0" class="text-xs text-ink-muted py-2">
      No songs queued for this round.
    </div>

    <div v-else class="flex flex-col gap-1">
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
        @dragstart="emit('drag-start', $event, round.gameRoundNumber, slot)"
        @dragover="emit('drag-over', $event, round.gameRoundNumber, slot)"
        @dragleave="emit('drag-leave', round.gameRoundNumber, slot.songNumber)"
        @drop="emit('drop', $event, round.gameRoundNumber, slot)"
        @dragend="emit('drag-end')"
      >
        <div class="flex items-center justify-between gap-2 flex-wrap">
          <div class="flex items-center gap-2 min-w-0 flex-1">
            <span
              class="text-ink-muted shrink-0 w-5 inline-flex justify-center"
              :title="isSlotLocked(slot) ? 'Locked' : 'Drag to reorder within round'"
            >
              <Lock v-if="isSlotLocked(slot)" :size="12" aria-hidden="true" />
              <GripVertical v-else :size="14" aria-hidden="true" />
            </span>
            <span class="text-xs font-mono text-ink-muted shrink-0 w-7">
              #{{ slot.songNumber }}
            </span>
            <img
              v-if="slot.albumArtUrl"
              :src="slot.albumArtUrl"
              :alt="slot.cleanTitle"
              class="ms-queue-thumb shrink-0"
            />
            <div class="min-w-0">
              <div class="font-semibold text-ink truncate text-xs">{{ slot.cleanTitle }}</div>
              <div class="text-ink-muted truncate text-[0.78rem]">
                {{ slot.artistName }}
              </div>
            </div>
          </div>

          <div class="flex items-center gap-1 shrink-0">
            <span
              v-if="isSlotLocked(slot)"
              class="text-xs mr-1"
              :class="slot.status === 'playing' ? 'text-accent font-semibold' : 'text-ink-muted'"
            >
              {{ slotStatusLabel(slot) }}
            </span>

            <template v-else>
              <button
                type="button"
                class="ms-btn ms-btn-sm ms-btn-ghost py-0.5 px-2 text-xs"
                :disabled="busy || getAdjacentUpcomingSongNumber(round, slot.songNumber, -1) === null"
                :aria-label="`Move song ${slot.songNumber} up in Round ${round.gameRoundNumber}`"
                title="Move up"
                @click="handleMoveByOffset(round, slot.songNumber, -1)"
              >
                &uarr;
              </button>
              <button
                type="button"
                class="ms-btn ms-btn-sm ms-btn-ghost py-0.5 px-2 text-xs"
                :disabled="busy || getAdjacentUpcomingSongNumber(round, slot.songNumber, 1) === null"
                :aria-label="`Move song ${slot.songNumber} down in Round ${round.gameRoundNumber}`"
                title="Move down"
                @click="handleMoveByOffset(round, slot.songNumber, 1)"
              >
                &darr;
              </button>
              <button
                type="button"
                class="ms-btn ms-btn-sm ms-btn-ghost py-0.5 px-2 text-xs"
                :disabled="busy || round.remainingPoolTracksCount <= 0"
                :title="
                  round.remainingPoolTracksCount <= 0
                    ? 'No unused songs left in this round\'s playlist'
                    : 'Swap with another song from this round\'s playlist'
                "
                @click="emit('open-swap-picker', round.gameRoundNumber, slot.songNumber)"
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
                class="ms-btn ms-btn-sm ms-btn-ghost text-danger py-0.5 px-2"
                :disabled="busy || round.songs.length <= 1"
                :title="
                  round.songs.length <= 1
                    ? 'Each round must keep at least 1 song'
                    : `Remove song ${slot.songNumber} from Round ${round.gameRoundNumber}`
                "
                :aria-label="`Remove song ${slot.songNumber} from Round ${round.gameRoundNumber}`"
                @click="emit('remove-song', round.gameRoundNumber, slot.songNumber)"
              >
                <Trash2 :size="13" aria-hidden="true" />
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
          class="mt-2 pt-2 border-t border-white/10"
        >
          <HostQueueTrackPickerModal
            :query="pickerQuery"
            :results="pickerResults"
            :loading="pickerLoading"
            :busy="busy"
            placeholder="Search tracks in this round's playlist to swap..."
            action-label="Swap in"
            @update:query="emit('update:pickerQuery', $event)"
            @select="emit('select-picker-track', $event)"
            @close="emit('close-picker')"
          />
        </div>
      </div>
    </div>

    <!-- Round Footer: Add Song from Round's Playlist -->
    <div
      v-if="!round.isCompleted"
      class="pt-2 border-t border-white/10 flex flex-col gap-2"
    >
      <div class="flex justify-between items-center flex-wrap gap-2">
        <button
          type="button"
          class="ms-btn ms-btn-sm ms-btn-ghost"
          :disabled="
            busy ||
            round.effectiveSongsCount >= MAX_SONGS_PER_ROUND ||
            round.remainingPoolTracksCount <= 0
          "
          @click="emit('open-add-picker', round.gameRoundNumber)"
        >
          {{
            activePicker?.mode === 'add' && activePicker.gameRoundNumber === round.gameRoundNumber
              ? 'Close Add Song'
              : `+ Add Song to Round ${round.gameRoundNumber}`
          }}
        </button>
        <span v-if="round.remainingPoolTracksCount <= 0" class="text-xs text-ink-muted">
          All songs from this playlist are already in this round.
        </span>
        <span
          v-else-if="round.effectiveSongsCount >= MAX_SONGS_PER_ROUND"
          class="text-xs text-ink-muted"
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
        <HostQueueTrackPickerModal
          :query="pickerQuery"
          :results="pickerResults"
          :loading="pickerLoading"
          :busy="busy"
          placeholder="Search unused tracks in this round's playlist..."
          action-label="+ Add"
          action-accent
          @update:query="emit('update:pickerQuery', $event)"
          @select="emit('select-picker-track', $event)"
          @close="emit('close-picker')"
        />
      </div>
    </div>
  </div>
</template>

<style scoped>
.ms-queue-row {
  padding: 0.55rem 0.7rem;
  border-radius: 0.45rem;
  border: 1px solid rgb(255 255 255 / 0.1);
  background-color: rgb(255 255 255 / 0.025);
}

@media (prefers-reduced-motion: no-preference) {
  .ms-queue-row {
    transition:
      background-color 120ms ease,
      border-color 120ms ease;
  }
}

.ms-queue-row:not(.ms-queue-row--locked) {
  cursor: grab;
}

.ms-queue-row:not(.ms-queue-row--locked):hover {
  background-color: rgb(255 255 255 / 0.05);
  border-color: var(--color-border-strong);
}

.ms-queue-row--locked {
  opacity: 0.78;
  background-color: rgb(255 255 255 / 0.015);
}

.ms-queue-row--playing {
  opacity: 1;
  border-color: var(--color-accent);
  background-color: rgb(222 15 87 / 0.14);
}

.ms-queue-row--drop-target {
  border-color: var(--color-gold);
  background-color: rgb(255 184 0 / 0.14);
}

.ms-queue-thumb {
  width: 32px;
  height: 32px;
  border-radius: 0.3rem;
  object-fit: cover;
  border: 1px solid var(--color-border);
}
</style>
