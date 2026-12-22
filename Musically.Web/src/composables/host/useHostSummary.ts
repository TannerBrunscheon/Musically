import { shallowRef, watch, type Ref } from 'vue';
import { useSummaryCountdown } from '@/composables/useGameTimers';
import type { GameHubClient } from '@/services/gameHubClient';
import {
  type HostActiveSongDto,
  type HostUpNextSongDto,
  type LiveSolveFeedEntry,
  RoomStatus,
} from '@/types/game';

const MAX_LIVE_SOLVE_FEED_ENTRIES = 50;

export interface UseHostSummaryOptions {
  hub: GameHubClient;
  roomCode: Ref<string | null>;
  status: Ref<RoomStatus>;
  isSummaryStage: Ref<boolean>;
  autoAdvanceEnabled: Ref<boolean>;
  summaryDurationMs: Ref<number>;
  requireHostToken: () => string;
  setBusyAction: (busy: boolean) => void;
  setErrorMessage: (message: string | null) => void;
}

/**
 * Owns Host Admin Console live active-song metadata, real-time solve feed entries,
 * summary auto-advance countdown timer, and Stage reveal completion tracking.
 */
export function useHostSummary(options: UseHostSummaryOptions) {
  const hostActiveSong = shallowRef<HostActiveSongDto | null>(null);
  const hostUpNextSong = shallowRef<HostUpNextSongDto | null>(null);
  const liveSolveFeed = shallowRef<LiveSolveFeedEntry[]>([]);
  const scoreboardRevealed = shallowRef(false);
  const showJoinQrOverlay = shallowRef(false);
  const displayConnectionCount = shallowRef(0);

  let solveEntrySeq = 0;

  const { summaryRemainingMs, startSummaryCountdown, stopSummaryTimer } = useSummaryCountdown(
    options.isSummaryStage,
    options.autoAdvanceEnabled,
    options.summaryDurationMs,
  );

  watch(
    [options.autoAdvanceEnabled, options.summaryDurationMs],
    ([autoAdvance]) => {
      if (!options.isSummaryStage.value) {
        return;
      }
      if (!autoAdvance) {
        stopSummaryTimer();
      } else if (scoreboardRevealed.value) {
        startSummaryCountdown(0);
      }
    },
    { flush: 'sync' },
  );

  function recordSolveNotification(
    playerId: string,
    displayName: string,
    target: string,
    pointsAwarded: number,
    totalScore: number,
    solveTimeMs: number,
    fullySolved: boolean,
  ): void {
    const entry: LiveSolveFeedEntry = {
      id: `${playerId}-${target}-${++solveEntrySeq}`,
      playerId,
      displayName,
      target,
      pointsAwarded,
      totalScore,
      solveTimeMs,
      fullySolved,
    };
    liveSolveFeed.value = [entry, ...liveSolveFeed.value].slice(0, MAX_LIVE_SOLVE_FEED_ENTRIES);
  }

  function applyScoreboardRevealedLocally(): void {
    const wasRevealed = scoreboardRevealed.value;
    scoreboardRevealed.value = true;
    if (!wasRevealed && options.isSummaryStage.value && options.autoAdvanceEnabled.value) {
      startSummaryCountdown(0);
    }
  }

  async function handleRevealScoreboard(): Promise<void> {
    if (
      !options.roomCode.value ||
      (!options.isSummaryStage.value && options.status.value !== RoomStatus.Finished)
    ) {
      return;
    }
    options.setBusyAction(true);
    options.setErrorMessage(null);
    try {
      await options.hub.host.completeScoreboardReveal(
        options.roomCode.value,
        options.requireHostToken(),
      );
      applyScoreboardRevealedLocally();
    } catch (err) {
      options.setErrorMessage(
        err instanceof Error ? err.message : 'Failed to reveal Stage scoreboard.',
      );
    } finally {
      options.setBusyAction(false);
    }
  }

  async function handleToggleJoinQrOverlay(): Promise<void> {
    if (!options.roomCode.value) {
      return;
    }
    const nextValue = !showJoinQrOverlay.value;
    options.setBusyAction(true);
    options.setErrorMessage(null);
    try {
      await options.hub.host.setStageJoinQrOverlay(
        options.roomCode.value,
        options.requireHostToken(),
        nextValue,
      );
      showJoinQrOverlay.value = nextValue;
    } catch (err) {
      options.setErrorMessage(
        err instanceof Error ? err.message : 'Failed to toggle Stage Join QR overlay.',
      );
    } finally {
      options.setBusyAction(false);
    }
  }

  function resetSummaryState(): void {
    hostActiveSong.value = null;
    hostUpNextSong.value = null;
    liveSolveFeed.value = [];
    scoreboardRevealed.value = false;
    showJoinQrOverlay.value = false;
    displayConnectionCount.value = 0;
    stopSummaryTimer();
  }

  return {
    hostActiveSong,
    hostUpNextSong,
    liveSolveFeed,
    scoreboardRevealed,
    showJoinQrOverlay,
    displayConnectionCount,
    summaryRemainingMs,
    startSummaryCountdown,
    stopSummaryTimer,
    recordSolveNotification,
    applyScoreboardRevealedLocally,
    handleRevealScoreboard,
    handleToggleJoinQrOverlay,
    resetSummaryState,
  };
}
