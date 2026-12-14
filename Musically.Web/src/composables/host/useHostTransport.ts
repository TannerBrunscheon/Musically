import type { DeepReadonly, Ref } from 'vue';
import type { GameHubClient } from '@/services/gameHubClient';
import { RoomStatus } from '@/types/game';

export interface HostTransportDeps {
  hub: GameHubClient;
  roomCode: DeepReadonly<Ref<string | null>>;
  status: DeepReadonly<Ref<RoomStatus>>;
  currentRoundId: DeepReadonly<Ref<string | null>>;
  isSummaryStage: DeepReadonly<Ref<boolean>>;
  requireHostToken: () => string;
  setBusyAction: (busy: boolean) => void;
  setErrorMessage: (message: string | null) => void;
  setAudioErrorMessage: (message: string | null) => void;
  unlockFromGesture: () => Promise<void>;
  resumePlayback: (onResumed: () => void) => Promise<void>;
  syncFromPauseEvent: () => void;
  fadeOutForNextStep: () => Promise<void>;
  startUiTimer: () => void;
  stopSummaryTimer: () => void;
}

/**
 * Encapsulates Host playback transport commands (Start Round 1, Pause, Resume Audio, Skip,
 * Next Song, Next Round, Finish Game) cleanly separated from setup, queue, and settings state.
 */
export function useHostTransport(deps: HostTransportDeps) {
  async function runBusyTransport(
    fallbackMessage: string,
    operation: () => Promise<void>,
    onError?: (message: string) => void,
  ): Promise<void> {
    deps.setBusyAction(true);
    deps.setErrorMessage(null);
    try {
      await operation();
    } catch (err) {
      const message = err instanceof Error ? err.message : fallbackMessage;
      deps.setErrorMessage(message);
      onError?.(message);
    } finally {
      deps.setBusyAction(false);
    }
  }

  async function handleEnableAudioAndStart(): Promise<void> {
    const code = deps.roomCode.value;
    if (!code) {
      return;
    }
    await runBusyTransport(
      'Failed to unlock audio or start round.',
      async () => {
        await deps.unlockFromGesture();
        await deps.hub.host.startNextRound(code, deps.requireHostToken());
      },
      deps.setAudioErrorMessage,
    );
  }

  async function handlePausePlayback(): Promise<void> {
    const code = deps.roomCode.value;
    const roundId = deps.currentRoundId.value;
    if (!code || !roundId || deps.status.value !== RoomStatus.Playing) {
      return;
    }
    await runBusyTransport('Unable to pause playback.', async () => {
      await deps.hub.host.pausePlayback(code, deps.requireHostToken(), roundId);
      deps.syncFromPauseEvent();
    });
  }

  async function handleSkipCurrentSong(): Promise<void> {
    const code = deps.roomCode.value;
    const roundId = deps.currentRoundId.value;
    if (!code || !roundId) {
      return;
    }
    await runBusyTransport('Unable to skip current song.', async () => {
      await deps.hub.host.skipCurrentSong(code, deps.requireHostToken(), roundId);
    });
  }

  async function handleResumeAudioClick(): Promise<void> {
    await runBusyTransport(
      'Unable to resume audio playback.',
      async () => {
        await deps.resumePlayback(() => deps.startUiTimer());
      },
      deps.setAudioErrorMessage,
    );
  }

  async function advanceSummaryStage(isSongAdvance: boolean): Promise<void> {
    const code = deps.roomCode.value;
    if (!code) {
      return;
    }
    deps.stopSummaryTimer();
    await runBusyTransport('Failed to start next track.', async () => {
      await deps.fadeOutForNextStep();
      if (!deps.isSummaryStage.value) {
        return;
      }
      if (isSongAdvance) {
        await deps.hub.host.startNextSong(code, deps.requireHostToken());
      } else {
        await deps.hub.host.startNextRound(code, deps.requireHostToken());
      }
    });
  }

  async function handleFinishGame(): Promise<void> {
    const code = deps.roomCode.value;
    if (!code) {
      return;
    }
    deps.stopSummaryTimer();
    await runBusyTransport('Failed to finish game.', async () => {
      await deps.fadeOutForNextStep();
      if (!deps.isSummaryStage.value) {
        return;
      }
      await deps.hub.host.finishGame(code, deps.requireHostToken());
    });
  }

  return {
    handleEnableAudioAndStart,
    handlePausePlayback,
    handleSkipCurrentSong,
    handleResumeAudioClick,
    handleNextSong: () => advanceSummaryStage(true),
    handleNextRound: () => advanceSummaryStage(false),
    handleFinishGame,
  };
}
