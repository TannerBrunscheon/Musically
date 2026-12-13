import { computed, shallowRef, type Ref } from 'vue';
import type { GameHubClient } from '@/services/gameHubClient';
import type {
  RoomOptionsDto,
  ScoringMode,
  UpdateRoomOptionsInputDto,
} from '@/types/game';
import {
  clampSummaryDurationMs,
  DEFAULT_SUMMARY_DURATION_MS,
} from '@/utils/maskUtils';
import {
  clampRevealIntervalMs,
  DEFAULT_REVEAL_INTERVAL_MS,
} from '@/utils/scoreboardReveal';

export interface UseHostRoomOptionsParams {
  hub: GameHubClient;
  roomCode: Ref<string | null>;
  scoringMode: Ref<ScoringMode>;
  isSummaryStage: Ref<boolean>;
  scoreboardRevealed: Ref<boolean>;
  requireHostToken: () => string;
  startSummaryCountdown: (elapsedMs?: number) => void;
  stopSummaryTimer: () => void;
  setErrorMessage: (message: string | null) => void;
}

/**
 * Owns Host-configurable Room & Round Options state (auto-advance pacing, summary delay,
 * early-song-end toggle, reveal speed) and option mutation RPCs.
 */
export function useHostRoomOptions(params: UseHostRoomOptionsParams) {
  const autoAdvanceEnabled = shallowRef(false);
  const summaryDelaySeconds = shallowRef(DEFAULT_SUMMARY_DURATION_MS / 1000);
  const endSongEarlyEnabled = shallowRef(true);
  const scoreboardRevealIntervalMs = shallowRef(DEFAULT_REVEAL_INTERVAL_MS);

  const summaryDurationMs = computed(() =>
    clampSummaryDurationMs(summaryDelaySeconds.value * 1000),
  );

  function applyRoomOptions(options: RoomOptionsDto): void {
    params.scoringMode.value = options.scoringMode;
    endSongEarlyEnabled.value = options.endSongEarlyEnabled;
    autoAdvanceEnabled.value = options.autoAdvanceEnabled;
    summaryDelaySeconds.value = Math.round(clampSummaryDurationMs(options.summaryDurationMs) / 1000);
    scoreboardRevealIntervalMs.value = clampRevealIntervalMs(options.scoreboardRevealIntervalMs);
  }

  function initializeCreatedOptions(
    autoAdvance: boolean,
    clampedSummaryMs: number,
    endSongEarly: boolean,
    revealIntervalMs: number,
  ): void {
    autoAdvanceEnabled.value = autoAdvance;
    summaryDelaySeconds.value = Math.round(clampedSummaryMs / 1000);
    endSongEarlyEnabled.value = endSongEarly;
    scoreboardRevealIntervalMs.value = revealIntervalMs;
  }

  async function handleUpdateRoomOptions(patch: UpdateRoomOptionsInputDto): Promise<boolean> {
    if (!params.roomCode.value) {
      return false;
    }
    params.setErrorMessage(null);
    try {
      const updated = await params.hub.updateRoomOptions(
        params.roomCode.value,
        params.requireHostToken(),
        patch,
      );
      applyRoomOptions(updated);
      if (params.isSummaryStage.value) {
        if (!updated.autoAdvanceEnabled) {
          params.stopSummaryTimer();
        } else if (params.scoreboardRevealed.value) {
          params.startSummaryCountdown(0);
        }
      }
      return true;
    } catch (err) {
      params.setErrorMessage(
        err instanceof Error ? err.message : 'Failed to update room options.',
      );
      return false;
    }
  }

  async function handleAutoAdvanceChange(): Promise<void> {
    if (!params.roomCode.value) {
      return;
    }
    const clampedMs = summaryDurationMs.value;
    summaryDelaySeconds.value = Math.round(clampedMs / 1000);
    await handleUpdateRoomOptions({
      autoAdvanceEnabled: autoAdvanceEnabled.value,
      summaryDurationMs: clampedMs,
    });
  }

  return {
    autoAdvanceEnabled,
    summaryDelaySeconds,
    endSongEarlyEnabled,
    scoreboardRevealIntervalMs,
    summaryDurationMs,
    applyRoomOptions,
    initializeCreatedOptions,
    handleUpdateRoomOptions,
    handleAutoAdvanceChange,
  };
}
