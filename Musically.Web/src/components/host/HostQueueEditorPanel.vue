<script setup lang="ts">
import { computed, onMounted, onScopeDispose, shallowRef } from 'vue';
import HostQueueRoundCard, { type ActivePickerState } from '@/components/host/HostQueueRoundCard.vue';
import { useOptionalHostSession } from '@/composables/host/hostSessionContext';
import { useQueueDragDrop } from '@/composables/host/useQueueDragDrop';
import { useQueueSpotifyPlaylists } from '@/composables/host/useQueueSpotifyPlaylists';
import { useHostQueue } from '@/composables/useHostQueue';
import { useAuthStore } from '@/stores/useAuthStore';
import type {
  MusicProviderType,
  PlaylistTrackOptionDto,
  RoomQueueDto,
  SpotifyPlaylistSummary,
} from '@/types/game';

const props = defineProps<{
  queue?: RoomQueueDto | null;
  loading?: boolean;
  busy?: boolean;
  errorMessage?: string | null;
  spotifyConnected?: boolean;
  spotifyPlaylists?: SpotifyPlaylistSummary[];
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

const activePicker = shallowRef<ActivePickerState | null>(null);
const pickerQuery = shallowRef('');
const pickerResults = shallowRef<PlaylistTrackOptionDto[]>([]);
const pickerLoading = shallowRef(false);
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
        :disabled="resolvedLoading || resolvedBusy"
        @click="handleRefresh"
      >
        {{ resolvedLoading ? 'Refreshing...' : 'Refresh Queue' }}
      </button>
    </div>

    <div v-if="resolvedErrorMessage" class="alert alert-danger py-2 small mb-0">
      {{ resolvedErrorMessage }}
    </div>

    <div v-if="resolvedLoading && !resolvedQueue" class="text-secondary small py-4 text-center">
      Loading room song queue...
    </div>

    <div v-else-if="!resolvedQueue || resolvedQueue.rounds.length === 0" class="text-secondary small py-3">
      No pre-materialized round queues are configured for this room.
    </div>

    <div v-else class="d-flex flex-column gap-3">
      <HostQueueRoundCard
        v-for="round in resolvedQueue.rounds"
        :key="round.gameRoundNumber"
        :round="round"
        :busy="resolvedBusy"
        :spotify-connected="resolvedSpotifyConnected"
        :spotify-playlists="resolvedSpotifyPlaylists"
        :active-picker="activePicker"
        :picker-query="pickerQuery"
        :picker-results="pickerResults"
        :picker-loading="pickerLoading"
        :is-slot-locked="dragDrop.isSlotLocked"
        :is-drop-target="dragDrop.isDropTarget"
        @move-song="dispatchMoveSong"
        @remove-song="handleRemoveSong"
        @set-song-count="handleSetSongCount"
        @shuffle-round="handleShuffleRound"
        @change-playlist="handleChangePlaylist"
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
