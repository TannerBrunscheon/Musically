import { computed, shallowRef, type DeepReadonly, type Ref } from 'vue';
import { type GameHubClient, gameHubClient } from '@/services/gameHubClient';
import type {
  MusicProviderType,
  PlaylistTrackOptionDto,
  RoomQueueDto,
} from '@/types/game';

export interface UseHostQueueOptions {
  roomCode: DeepReadonly<Ref<string | null>>;
  requireHostToken: () => string;
  hub?: GameHubClient;
}

/**
 * Pure helper computing a new within-round upcoming track-ID order when moving one upcoming slot
 * to another upcoming slot position inside the same GameRound. Returns null if the move is invalid.
 */
export function computeWithinRoundUpcomingOrder(
  queue: RoomQueueDto | null,
  gameRoundNumber: number,
  fromSongNumber: number,
  toSongNumber: number,
): string[] | null {
  if (!queue || fromSongNumber === toSongNumber) {
    return null;
  }

  const round = queue.rounds.find((r) => r.gameRoundNumber === gameRoundNumber);
  if (!round || round.isCompleted) {
    return null;
  }

  const upcoming = round.songs.filter((s) => s.status === 'upcoming');
  const fromIdx = upcoming.findIndex((s) => s.songNumber === fromSongNumber);
  const toIdx = upcoming.findIndex((s) => s.songNumber === toSongNumber);
  if (fromIdx < 0 || toIdx < 0 || fromIdx === toIdx) {
    return null;
  }

  const next = upcoming.map((s) => s.trackId);
  const [moved] = next.splice(fromIdx, 1);
  if (!moved) {
    return null;
  }
  next.splice(toIdx, 0, moved);
  return next;
}

/**
 * Manages the Host's private upcoming song queue state, within-round reordering, swapping,
 * search-and-add, and unstarted-round playlist switching.
 */
export function useHostQueue(options: UseHostQueueOptions) {
  const hub = options.hub ?? gameHubClient;
  const queue = shallowRef<RoomQueueDto | null>(null);
  const queueLoading = shallowRef(false);
  const queueBusy = shallowRef(false);
  const queueError = shallowRef<string | null>(null);

  const upcomingSongCount = computed(() => {
    if (!queue.value) {
      return 0;
    }
    let count = 0;
    for (const round of queue.value.rounds) {
      for (const slot of round.songs) {
        if (slot.status === 'upcoming') {
          count += 1;
        }
      }
    }
    return count;
  });

  function applyQueueUpdate(next: RoomQueueDto): void {
    queue.value = next;
  }

  function resetQueue(): void {
    queue.value = null;
    queueLoading.value = false;
    queueBusy.value = false;
    queueError.value = null;
  }

  async function runQueueMutation(
    fallbackError: string,
    operation: (roomCode: string, hostToken: string) => Promise<RoomQueueDto>,
  ): Promise<boolean> {
    const code = options.roomCode.value;
    if (!code) {
      return false;
    }
    queueBusy.value = true;
    queueError.value = null;
    try {
      queue.value = await operation(code, options.requireHostToken());
      return true;
    } catch (err) {
      queueError.value = err instanceof Error ? err.message : fallbackError;
      return false;
    } finally {
      queueBusy.value = false;
    }
  }

  async function loadQueue(): Promise<void> {
    const code = options.roomCode.value;
    if (!code) {
      return;
    }
    queueLoading.value = true;
    queueError.value = null;
    try {
      queue.value = await hub.queue.getUpcomingQueue(code, options.requireHostToken());
    } catch (err) {
      queueError.value = err instanceof Error ? err.message : 'Unable to load upcoming song queue.';
    } finally {
      queueLoading.value = false;
    }
  }

  function reorderRound(
    gameRoundNumber: number,
    orderedUpcomingTrackIds: string[],
  ): Promise<boolean> {
    return runQueueMutation('Unable to reorder round queue.', (code, token) =>
      hub.queue.reorderRoundQueue(code, token, gameRoundNumber, orderedUpcomingTrackIds),
    );
  }

  async function moveSongInRound(
    gameRoundNumber: number,
    fromSongNumber: number,
    toSongNumber: number,
  ): Promise<boolean> {
    const nextOrder = computeWithinRoundUpcomingOrder(
      queue.value,
      gameRoundNumber,
      fromSongNumber,
      toSongNumber,
    );
    if (!nextOrder) {
      return false;
    }
    return reorderRound(gameRoundNumber, nextOrder);
  }

  async function searchRoundTracks(
    gameRoundNumber: number,
    query: string,
    limit = 25,
  ): Promise<PlaylistTrackOptionDto[]> {
    const code = options.roomCode.value;
    if (!code) {
      return [];
    }
    try {
      return await hub.queue.searchRoundPlaylistTracks(
        code,
        options.requireHostToken(),
        gameRoundNumber,
        query.trim() || null,
        limit,
      );
    } catch (err) {
      queueError.value = err instanceof Error ? err.message : 'Unable to search playlist tracks.';
      return [];
    }
  }

  function replaceSongInRound(
    gameRoundNumber: number,
    songNumber: number,
    replacementTrackId: string,
  ): Promise<boolean> {
    return runQueueMutation('Unable to replace queued song.', (code, token) =>
      hub.queue.replaceQueuedTrack(code, token, gameRoundNumber, songNumber, replacementTrackId),
    );
  }

  function addSongToRound(gameRoundNumber: number, trackId: string): Promise<boolean> {
    return runQueueMutation('Unable to add song to round.', (code, token) =>
      hub.queue.addTrackToRoundQueue(code, token, gameRoundNumber, trackId),
    );
  }

  function removeSongFromRound(gameRoundNumber: number, songNumber: number): Promise<boolean> {
    return runQueueMutation('Unable to remove song from round.', (code, token) =>
      hub.queue.removeQueuedTrack(code, token, gameRoundNumber, songNumber),
    );
  }

  function setRoundSongCount(gameRoundNumber: number, targetSongCount: number): Promise<boolean> {
    return runQueueMutation('Unable to update round song count.', (code, token) =>
      hub.queue.setRoundSongCount(code, token, gameRoundNumber, targetSongCount),
    );
  }

  function shuffleRound(gameRoundNumber: number): Promise<boolean> {
    return runQueueMutation('Unable to shuffle round songs.', (code, token) =>
      hub.queue.shuffleRoundQueue(code, token, gameRoundNumber),
    );
  }

  function changeRoundPlaylist(
    gameRoundNumber: number,
    providerType: MusicProviderType,
    externalPlaylistId: string | null,
    playlistName: string | null,
  ): Promise<boolean> {
    return runQueueMutation('Unable to switch round playlist.', (code, token) =>
      hub.queue.updateRoundPlaylist(
        code,
        token,
        gameRoundNumber,
        providerType,
        externalPlaylistId,
        playlistName,
      ),
    );
  }

  function addGameRound(
    providerType: MusicProviderType,
    externalPlaylistId: string | null,
    playlistName: string | null,
    songCount: number,
  ): Promise<boolean> {
    return runQueueMutation('Unable to add game round.', (code, token) =>
      hub.queue.addGameRound(code, token, providerType, externalPlaylistId, playlistName, songCount),
    );
  }

  function removeGameRound(gameRoundNumber: number): Promise<boolean> {
    return runQueueMutation('Unable to remove game round.', (code, token) =>
      hub.queue.removeGameRound(code, token, gameRoundNumber),
    );
  }

  return {
    queue,
    queueLoading,
    queueBusy,
    queueError,
    upcomingSongCount,
    applyQueueUpdate,
    resetQueue,
    loadQueue,
    reorderRound,
    moveSongInRound,
    searchRoundTracks,
    replaceSongInRound,
    addSongToRound,
    removeSongFromRound,
    setRoundSongCount,
    shuffleRound,
    changeRoundPlaylist,
    addGameRound,
    removeGameRound,
  };
}
