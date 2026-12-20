import { computed, ref, shallowRef, type Ref } from 'vue';
import type { GameHubClient } from '@/services/gameHubClient';
import {
  EndSongEarlyMode,
  type RoomOptionsDto,
  type ScoringMode,
  type UpdateRoomOptionsInputDto,
} from '@/types/game';
import { cloneRoomOptions, createDefaultRoomOptions } from '@/utils/gameRulePresets';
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
  requireHostToken: () => string;
  setErrorMessage: (message: string | null) => void;
}

/**
 * Owns Host-configurable Room & Round Options state (nested Game Rules sub-records plus
 * live AV/pacing controls) and option mutation RPCs.
 */
export function useHostRoomOptions(params: UseHostRoomOptionsParams) {
  const roomOptions = ref<RoomOptionsDto>(createDefaultRoomOptions());
  const autoAdvanceEnabled = shallowRef(false);
  const summaryDelaySeconds = shallowRef(DEFAULT_SUMMARY_DURATION_MS / 1000);
  const scoreboardRevealIntervalMs = shallowRef(DEFAULT_REVEAL_INTERVAL_MS);

  const endSongEarlyEnabled = computed(
    () => roomOptions.value.pacing.endSongEarlyMode !== EndSongEarlyMode.Off,
  );

  const summaryDurationMs = computed(() =>
    clampSummaryDurationMs(summaryDelaySeconds.value * 1000),
  );

  function applyRoomOptions(options: RoomOptionsDto): void {
    const cloned = cloneRoomOptions(options);
    roomOptions.value = cloned;
    params.scoringMode.value = cloned.scoring.scoringMode;
    autoAdvanceEnabled.value = cloned.autoAdvanceEnabled;
    summaryDelaySeconds.value = Math.round(clampSummaryDurationMs(cloned.summaryDurationMs) / 1000);
    scoreboardRevealIntervalMs.value = clampRevealIntervalMs(cloned.scoreboardRevealIntervalMs);
  }

  function initializeCreatedOptions(
    autoAdvance: boolean,
    clampedSummaryMs: number,
    endSongEarly: boolean,
    revealIntervalMs: number,
    fullOptions?: RoomOptionsDto,
  ): void {
    if (fullOptions) {
      applyRoomOptions({
        ...cloneRoomOptions(fullOptions),
        autoAdvanceEnabled: autoAdvance,
        summaryDurationMs: clampedSummaryMs,
        scoreboardRevealIntervalMs: revealIntervalMs,
      });
      return;
    }

    const base = createDefaultRoomOptions();
    base.scoring.scoringMode = params.scoringMode.value;
    base.pacing.endSongEarlyMode = endSongEarly
      ? EndSongEarlyMode.AllSolved
      : EndSongEarlyMode.Off;
    base.autoAdvanceEnabled = autoAdvance;
    base.summaryDurationMs = clampedSummaryMs;
    base.scoreboardRevealIntervalMs = revealIntervalMs;
    applyRoomOptions(base);
  }

  async function handleUpdateRoomOptions(patch: UpdateRoomOptionsInputDto): Promise<boolean> {
    if (!params.roomCode.value) {
      return false;
    }
    params.setErrorMessage(null);
    try {
      const updated = await params.hub.options.updateRoomOptions(
        params.roomCode.value,
        params.requireHostToken(),
        patch,
      );
      applyRoomOptions(updated);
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
    roomOptions,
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
