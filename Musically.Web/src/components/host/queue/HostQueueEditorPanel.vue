<script setup lang="ts">
import { Plus, X } from '@lucide/vue';
import { computed, onMounted, onScopeDispose, shallowRef } from 'vue';
import HostQueueRoundCard, { type ActivePickerState } from '@/components/host/queue/HostQueueRoundCard.vue';
import InfoTooltip from '@/components/shared/InfoTooltip.vue';
import { useOptionalHostSession } from '@/composables/host/hostSessionContext';
import { useQueueDragDrop } from '@/composables/host/useQueueDragDrop';
import { useQueueSpotifyPlaylists } from '@/composables/host/useQueueSpotifyPlaylists';
import { useHostQueue } from '@/composables/host/useHostQueue';
import { useAuthStore } from '@/stores/useAuthStore';
import {
  type MusicProviderType,
  type PlaylistTrackOptionDto,
  type RoomQueueDto,
  RoomStatus,
  type RoundThemeConfigDto,
  type SpotifyPlaylistSummary,
} from '@/types/game';

const props = defineProps<{
  queue?: RoomQueueDto | null;
  loading?: boolean;
  busy?: boolean;
  errorMessage?: string | null;
  spotifyConnected?: boolean;
  spotifyPlaylists?: SpotifyPlaylistSummary[];
  onlyGameRoundNumber?: number;
  rafflesEnabled?: boolean;
  defaultSongDurationSeconds?: number;
  searchRoundTracks?: (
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
  'add-round': [
    providerType: MusicProviderType,
    externalPlaylistId: string | null,
    playlistName: string | null,
    songCount: number,
  ];
  'remove-round': [gameRoundNumber: number];
  'update-theme-config': [gameRoundNumber: number, config: RoundThemeConfigDto];
  'update-song-duration': [gameRoundNumber: number, songDurationSecondsOverride: number | null];
}>();

const session = useOptionalHostSession();
const authStore = useAuthStore();
const sessionQueue = session
  ? useHostQueue({
      hub: session.hub,
      roomCode: session.roomCode,
      requireHostToken: session.requireHostToken,
    })
  : null;
const queueSpotify = session
  ? useQueueSpotifyPlaylists(() => authStore.isAuthenticated)
  : null;

const resolvedQueue = computed(() => (sessionQueue ? sessionQueue.queue.value : (props.queue ?? null)));
const resolvedLoading = computed(() =>
  sessionQueue ? sessionQueue.queueLoading.value : Boolean(props.loading),
);
const resolvedBusy = computed(() =>
  sessionQueue ? sessionQueue.queueBusy.value : Boolean(props.busy),
);
const resolvedErrorMessage = computed(() =>
  sessionQueue ? sessionQueue.queueError.value : (props.errorMessage ?? null),
);
const resolvedSpotifyConnected = computed(() =>
  queueSpotify ? queueSpotify.spotifyConnectedForQueue.value : Boolean(props.spotifyConnected),
);
const resolvedSpotifyPlaylists = computed(() =>
  queueSpotify ? queueSpotify.spotifyPlaylistsForQueue.value : (props.spotifyPlaylists ?? []),
);

const visibleRounds = computed(() => {
  const rounds = resolvedQueue.value?.rounds ?? [];
  if (props.onlyGameRoundNumber !== undefined) {
    return rounds.filter((r) => r.gameRoundNumber === props.onlyGameRoundNumber);
  }
  return rounds;
});

const activePicker = shallowRef<ActivePickerState | null>(null);
const pickerQuery = shallowRef('');
const pickerResults = shallowRef<PlaylistTrackOptionDto[]>([]);
const pickerLoading = shallowRef(false);
const showAddRoundForm = shallowRef(false);
const newRoundPlaylistValue = shallowRef('local:');
const newRoundSongCount = shallowRef(3);
let searchTimer: ReturnType<typeof setTimeout> | null = null;
let unsubscribeQueueUpdated: (() => void) | null = null;

function dispatchMoveSong(
  gameRoundNumber: number,
  fromSongNumber: number,
  toSongNumber: number,
): void {
  if (sessionQueue) {
    void sessionQueue.moveSongInRound(gameRoundNumber, fromSongNumber, toSongNumber);
    return;
  }
  emit('move-song', gameRoundNumber, fromSongNumber, toSongNumber);
}

const dragDrop = useQueueDragDrop(() => resolvedBusy.value, dispatchMoveSong);

async function runPickerSearch(gameRoundNumber: number, query: string): Promise<void> {
  pickerLoading.value = true;
  try {
    const searchFn = sessionQueue
      ? sessionQueue.searchRoundTracks
      : (props.searchRoundTracks ?? (async () => []));
    const results = await searchFn(gameRoundNumber, query, 25);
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

function handlePickerQueryUpdate(nextQuery: string): void {
  pickerQuery.value = nextQuery;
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
  if (!target || resolvedBusy.value) {
    return;
  }
  if (target.mode === 'swap' && target.songNumber !== undefined) {
    if (sessionQueue) {
      void sessionQueue.replaceSongInRound(target.gameRoundNumber, target.songNumber, track.trackId);
    } else {
      emit('replace-song', target.gameRoundNumber, target.songNumber, track.trackId);
    }
  } else if (target.mode === 'add') {
    if (sessionQueue) {
      void sessionQueue.addSongToRound(target.gameRoundNumber, track.trackId);
    } else {
      emit('add-song', target.gameRoundNumber, track.trackId);
    }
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
  if (sessionQueue) {
    void sessionQueue.removeSongFromRound(gameRoundNumber, songNumber);
    return;
  }
  emit('remove-song', gameRoundNumber, songNumber);
}

function handleSetSongCount(gameRoundNumber: number, targetSongCount: number): void {
  if (sessionQueue) {
    void sessionQueue.setRoundSongCount(gameRoundNumber, targetSongCount);
    return;
  }
  emit('set-song-count', gameRoundNumber, targetSongCount);
}

function handleShuffleRound(gameRoundNumber: number): void {
  if (sessionQueue) {
    void sessionQueue.shuffleRound(gameRoundNumber);
    return;
  }
  emit('shuffle-round', gameRoundNumber);
}

function handleChangePlaylist(
  gameRoundNumber: number,
  providerType: MusicProviderType,
  externalPlaylistId: string | null,
  playlistName: string | null,
): void {
  if (sessionQueue) {
    void sessionQueue.changeRoundPlaylist(
      gameRoundNumber,
      providerType,
      externalPlaylistId,
      playlistName,
    );
    return;
  }
  emit('change-playlist', gameRoundNumber, providerType, externalPlaylistId, playlistName);
}

function handleRefresh(): void {
  if (sessionQueue) {
    void sessionQueue.loadQueue();
    return;
  }
  emit('refresh');
}

const canMutateRounds = computed(() => {
  const q = resolvedQueue.value;
  if (!q || q.rounds.length === 0) {
    return false;
  }
  if (session) {
    if (session.live.status.value === RoomStatus.Finished) {
      return false;
    }
    const isFinalRoundSummary =
      session.live.status.value === RoomStatus.RoundSummary &&
      q.currentGameRoundNumber >= q.rounds.length;
    if (isFinalRoundSummary) {
      return false;
    }
  }
  return true;
});

const canAddAnotherRound = computed(() => {
  const q = resolvedQueue.value;
  return Boolean(q && canMutateRounds.value && q.rounds.length < 20);
});

const canRemoveRounds = computed(() => {
  const q = resolvedQueue.value;
  return Boolean(q && canMutateRounds.value && q.rounds.length > 1);
});

function toggleAddRoundForm(): void {
  if (showAddRoundForm.value) {
    showAddRoundForm.value = false;
    return;
  }
  const rounds = resolvedQueue.value?.rounds ?? [];
  const lastRound = rounds.length > 0 ? rounds[rounds.length - 1] : null;
  if (lastRound) {
    newRoundPlaylistValue.value =
      lastRound.providerType === 'spotify' && lastRound.externalPlaylistId
        ? `spotify:${lastRound.externalPlaylistId}`
        : 'local:';
    newRoundSongCount.value = Math.max(1, lastRound.effectiveSongsCount || 3);
  } else {
    newRoundPlaylistValue.value = 'local:';
    newRoundSongCount.value = 3;
  }
  showAddRoundForm.value = true;
}

function submitAddRound(): void {
  const raw = newRoundPlaylistValue.value;
  let providerType: MusicProviderType = 'local';
  let externalPlaylistId: string | null = null;
  let playlistName: string | null = 'Built-in Demo Pack';

  if (raw.startsWith('spotify:')) {
    const id = raw.slice('spotify:'.length);
    const pl = resolvedSpotifyPlaylists.value.find((p) => p.id === id);
    providerType = 'spotify';
    externalPlaylistId = id;
    playlistName = pl?.name ?? 'Spotify Playlist';
  }

  const songCount = Math.max(1, Math.min(50, Math.round(newRoundSongCount.value || 1)));
  showAddRoundForm.value = false;
  if (sessionQueue) {
    void sessionQueue.addGameRound(providerType, externalPlaylistId, playlistName, songCount);
    return;
  }
  emit('add-round', providerType, externalPlaylistId, playlistName, songCount);
}

function handleRemoveRound(gameRoundNumber: number): void {
  if (sessionQueue) {
    void sessionQueue.removeGameRound(gameRoundNumber);
    return;
  }
  emit('remove-round', gameRoundNumber);
}

onMounted(() => {
  if (session && sessionQueue) {
    unsubscribeQueueUpdated = session.hub.on('RoomQueueUpdated', sessionQueue.applyQueueUpdate);
    if (!sessionQueue.queue.value && !sessionQueue.queueLoading.value) {
      void sessionQueue.loadQueue();
    }
    void queueSpotify?.ensureQueuePlaylistsLoaded();
  }
});

onScopeDispose(() => {
  if (searchTimer !== null) {
    clearTimeout(searchTimer);
    searchTimer = null;
  }
  unsubscribeQueueUpdated?.();
  unsubscribeQueueUpdated = null;
});
</script>

<template>
  <section
    :class="
      onlyGameRoundNumber !== undefined
        ? 'flex flex-col gap-2'
        : 'ms-card p-4 flex flex-col gap-3'
    "
  >
    <div
      v-if="onlyGameRoundNumber === undefined"
      class="flex justify-between items-center flex-wrap gap-2"
    >
      <div>
        <h2 class="text-lg font-bold mb-1">Upcoming Song Queue</h2>
        <div class="text-xs text-ink-muted">
          Drag or use arrows to reorder upcoming songs within each round. Played and active songs
          are locked.
        </div>
      </div>
      <div class="flex items-center gap-2 flex-wrap">
        <button
          v-if="canAddAnotherRound"
          type="button"
          class="ms-btn ms-btn-sm ms-btn-outline-accent"
          :disabled="resolvedLoading || resolvedBusy"
          data-testid="toggle-add-round"
          @click="toggleAddRoundForm"
        >
          <X v-if="showAddRoundForm" :size="14" aria-hidden="true" />
          <Plus v-else :size="14" aria-hidden="true" />
          <span>{{ showAddRoundForm ? 'Cancel' : 'Add Round' }}</span>
        </button>
        <button
          type="button"
          class="ms-btn ms-btn-sm ms-btn-ghost"
          :disabled="resolvedLoading || resolvedBusy"
          @click="handleRefresh"
        >
          {{ resolvedLoading ? 'Refreshing...' : 'Refresh Queue' }}
        </button>
      </div>
    </div>

    <form
      v-if="showAddRoundForm && onlyGameRoundNumber === undefined"
      class="ms-subcard p-3 flex flex-wrap items-end gap-2"
      data-testid="add-round-form"
      @submit.prevent="submitAddRound"
    >
      <div class="flex-1 min-w-[12rem]">
        <div class="inline-flex items-center mb-1">
          <label for="newRoundPlaylist" class="text-xs text-ink-muted">
            Playlist
          </label>
          <InfoTooltip
            label="New Round Playlist"
            text="Choose the playlist for the new round. Defaults to the last round's playlist."
          />
        </div>
        <select
          id="newRoundPlaylist"
          v-model="newRoundPlaylistValue"
          class="ms-select ms-select-sm"
          :disabled="resolvedBusy"
        >
          <option value="local:">Built-in Demo Pack</option>
          <optgroup
            v-if="resolvedSpotifyConnected && resolvedSpotifyPlaylists.length > 0"
            label="Spotify Playlists"
          >
            <option
              v-for="pl in resolvedSpotifyPlaylists"
              :key="pl.id"
              :value="`spotify:${pl.id}`"
            >
              {{ pl.name }} ({{ pl.trackCount }})
            </option>
          </optgroup>
        </select>
      </div>
      <div class="w-[7rem]">
        <div class="inline-flex items-center mb-1">
          <label for="newRoundSongCount" class="text-xs text-ink-muted">
            Songs
          </label>
          <InfoTooltip
            label="New Round Songs"
            text="Number of songs to queue for this round. Short playlists automatically cap to available tracks."
          />
        </div>
        <input
          id="newRoundSongCount"
          v-model.number="newRoundSongCount"
          type="number"
          min="1"
          max="50"
          class="ms-input ms-input-sm font-mono"
          :disabled="resolvedBusy"
        />
      </div>
      <button
        type="submit"
        class="ms-btn ms-btn-sm ms-btn-accent px-3"
        :disabled="resolvedBusy"
        data-testid="submit-add-round"
      >
        Append Round
      </button>
    </form>

    <div v-if="resolvedErrorMessage" class="ms-alert ms-alert-danger py-2 text-xs mb-0">
      {{ resolvedErrorMessage }}
    </div>

    <div v-if="resolvedLoading && !resolvedQueue" class="text-ink-muted text-xs py-4 text-center">
      Loading room song queue...
    </div>

    <div v-else-if="!resolvedQueue || resolvedQueue.rounds.length === 0" class="text-ink-muted text-xs py-3">
      No pre-materialized round queues are configured for this room.
    </div>

    <div v-else class="flex flex-col gap-3">
      <HostQueueRoundCard
        v-for="round in visibleRounds"
        :key="round.gameRoundNumber"
        :round="round"
        :busy="resolvedBusy"
        :spotify-connected="resolvedSpotifyConnected"
        :spotify-playlists="resolvedSpotifyPlaylists"
        :active-picker="activePicker"
        :picker-query="pickerQuery"
        :picker-results="pickerResults"
        :picker-loading="pickerLoading"
        :can-remove-round="onlyGameRoundNumber === undefined && canRemoveRounds"
        :inline-mode="onlyGameRoundNumber !== undefined"
        :raffles-enabled="rafflesEnabled !== false"
        :default-song-duration-seconds="defaultSongDurationSeconds ?? 60"
        :is-slot-locked="dragDrop.isSlotLocked"
        :is-drop-target="dragDrop.isDropTarget"
        @move-song="dispatchMoveSong"
        @remove-song="handleRemoveSong"
        @set-song-count="handleSetSongCount"
        @shuffle-round="handleShuffleRound"
        @change-playlist="handleChangePlaylist"
        @remove-round="handleRemoveRound"
        @update-theme-config="(r, cfg) => emit('update-theme-config', r, cfg)"
        @update-song-duration="(r, sec) => emit('update-song-duration', r, sec)"
        @open-swap-picker="openSwapPicker"
        @open-add-picker="openAddPicker"
        @close-picker="closePicker"
        @update:picker-query="handlePickerQueryUpdate"
        @select-picker-track="selectPickerTrack"
        @drag-start="dragDrop.handleDragStart"
        @drag-over="dragDrop.handleDragOver"
        @drag-leave="dragDrop.handleDragLeave"
        @drop="dragDrop.handleDrop"
        @drag-end="dragDrop.handleDragEnd"
      />
    </div>
  </section>
</template>
