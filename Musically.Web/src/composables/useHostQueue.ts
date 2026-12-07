import { computed, ref, shallowRef, type Ref } from 'vue';
import { gameHubClient } from '@/services/gameHubClient';
import type {
  MusicProviderType,
  PlaylistTrackOptionDto,
  RoomQueueDto,
} from '@/types/game';

export interface UseHostQueueOptions {
  roomCode: Ref<string | null>;
  requireHostToken: () => string;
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
  const queue = shallowRef<RoomQueueDto | null>(null);
  const queueLoading = ref(false);
  const queueBusy = ref(false);
  const queueError = ref<string | null>(null);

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

  async function loadQueue(): Promise<void> {
    if (!options.roomCode.value) {
      return;
    }
    queueLoading.value = true;
    queueError.value = null;
    try {
      const loaded = await gameHubClient.getUpcomingQueue(
        options.roomCode.value,
        options.requireHostToken(),
      );
      queue.value = loaded;
    } catch (err) {
      queueError.value = err instanceof Error ? err.message : 'Unable to load upcoming song queue.';
    } finally {
      queueLoading.value = false;
    }
  }

  async function reorderRound(
    gameRoundNumber: number,
    orderedUpcomingTrackIds: string[],
  ): Promise<boolean> {
    if (!options.roomCode.value) {
      return false;
    }
    queueBusy.value = true;
    queueError.value = null;
    try {
      const updated = await gameHubClient.reorderRoundQueue(
        options.roomCode.value,
        options.requireHostToken(),
        gameRoundNumber,
        orderedUpcomingTrackIds,
      );
      queue.value = updated;
      return true;
    } catch (err) {
      queueError.value = err instanceof Error ? err.message : 'Unable to reorder round queue.';
      return false;
    } finally {
      queueBusy.value = false;
    }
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
    if (!options.roomCode.value) {
      return [];
    }
    try {
      return await gameHubClient.searchRoundPlaylistTracks(
        options.roomCode.value,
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

  async function replaceSongInRound(
    gameRoundNumber: number,
    songNumber: number,
    replacementTrackId: string,
  ): Promise<boolean> {
    if (!options.roomCode.value) {
      return false;
    }
    queueBusy.value = true;
    queueError.value = null;
    try {
      const updated = await gameHubClient.replaceQueuedTrack(
        options.roomCode.value,
        options.requireHostToken(),
        gameRoundNumber,
        songNumber,
        replacementTrackId,
      );
      queue.value = updated;
      return true;
    } catch (err) {
      queueError.value = err instanceof Error ? err.message : 'Unable to replace queued song.';
      return false;
    } finally {
      queueBusy.value = false;
    }
  }

  async function addSongToRound(gameRoundNumber: number, trackId: string): Promise<boolean> {
    if (!options.roomCode.value) {
      return false;
    }
    queueBusy.value = true;
    queueError.value = null;
    try {
      const updated = await gameHubClient.addTrackToRoundQueue(
        options.roomCode.value,
        options.requireHostToken(),
        gameRoundNumber,
        trackId,
      );
      queue.value = updated;
      return true;
    } catch (err) {
      queueError.value = err instanceof Error ? err.message : 'Unable to add song to round.';
      return false;
    } finally {
      queueBusy.value = false;
    }
  }

  async function removeSongFromRound(gameRoundNumber: number, songNumber: number): Promise<boolean> {
    if (!options.roomCode.value) {
      return false;
    }
    queueBusy.value = true;
    queueError.value = null;
    try {
      const updated = await gameHubClient.removeQueuedTrack(
        options.roomCode.value,
        options.requireHostToken(),
        gameRoundNumber,
        songNumber,
      );
      queue.value = updated;
      return true;
    } catch (err) {
      queueError.value = err instanceof Error ? err.message : 'Unable to remove song from round.';
      return false;
    } finally {
      queueBusy.value = false;
    }
  }

  async function setRoundSongCount(
    gameRoundNumber: number,
    targetSongCount: number,
  ): Promise<boolean> {
    if (!options.roomCode.value) {
      return false;
    }
    queueBusy.value = true;
    queueError.value = null;
    try {
      const updated = await gameHubClient.setRoundSongCount(
        options.roomCode.value,
        options.requireHostToken(),
        gameRoundNumber,
        targetSongCount,
      );
      queue.value = updated;
      return true;
    } catch (err) {
      queueError.value =
        err instanceof Error ? err.message : 'Unable to update round song count.';
      return false;
    } finally {
      queueBusy.value = false;
    }
  }

  async function shuffleRound(gameRoundNumber: number): Promise<boolean> {
    if (!options.roomCode.value) {
      return false;
    }
    queueBusy.value = true;
    queueError.value = null;
    try {
      const updated = await gameHubClient.shuffleRoundQueue(
        options.roomCode.value,
        options.requireHostToken(),
        gameRoundNumber,
      );
      queue.value = updated;
      return true;
    } catch (err) {
      queueError.value = err instanceof Error ? err.message : 'Unable to shuffle round songs.';
      return false;
    } finally {
      queueBusy.value = false;
    }
  }

  async function changeRoundPlaylist(
    gameRoundNumber: number,
    providerType: MusicProviderType,
    externalPlaylistId: string | null,
    playlistName: string | null,
  ): Promise<boolean> {
    if (!options.roomCode.value) {
      return false;
    }
    queueBusy.value = true;
    queueError.value = null;
    try {
      const updated = await gameHubClient.updateRoundPlaylist(
        options.roomCode.value,
        options.requireHostToken(),
        gameRoundNumber,
        providerType,
        externalPlaylistId,
        playlistName,
      );
      queue.value = updated;
      return true;
    } catch (err) {
      queueError.value = err instanceof Error ? err.message : 'Unable to switch round playlist.';
      return false;
    } finally {
      queueBusy.value = false;
    }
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
  };
}
