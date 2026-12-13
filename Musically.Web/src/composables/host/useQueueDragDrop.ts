import { shallowRef } from 'vue';
import type { QueuedSongSlotDto } from '@/types/game';

export interface DragSlotRef {
  gameRoundNumber: number;
  songNumber: number;
}

/**
 * Manages HTML5 drag-and-drop state for within-round upcoming queue track reordering.
 */
export function useQueueDragDrop(
  isBusy: () => boolean,
  onMoveSong: (gameRoundNumber: number, fromSongNumber: number, toSongNumber: number) => void,
) {
  const draggingSlot = shallowRef<DragSlotRef | null>(null);
  const dropTarget = shallowRef<DragSlotRef | null>(null);

  function isSlotLocked(slot: QueuedSongSlotDto): boolean {
    return slot.status !== 'upcoming';
  }

  function handleDragStart(
    event: DragEvent,
    gameRoundNumber: number,
    slot: QueuedSongSlotDto,
  ): void {
    if (isSlotLocked(slot) || isBusy()) {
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
    // Strictly within-round drag only: ignore drops across different rounds.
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
    if (
      source.gameRoundNumber !== gameRoundNumber ||
      source.songNumber === targetSlot.songNumber
    ) {
      return;
    }

    onMoveSong(gameRoundNumber, source.songNumber, targetSlot.songNumber);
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

  return {
    isSlotLocked,
    handleDragStart,
    handleDragOver,
    handleDragLeave,
    handleDrop,
    handleDragEnd,
    isDropTarget,
  };
}
