import { computed, onScopeDispose, ref, type Ref, watch } from 'vue';
import { gameHubClient } from '@/services/gameHubClient';
import { type GuessRejectedFeedback, RoomStatus } from '@/types/game';

const COOLDOWN_TICK_MS = 50;

/**
 * Owns active song guess input, cooldown countdown, and GuessAccepted/GuessRejected feedback
 * cleanly scoped to the playing panel's lifecycle.
 */
export function usePlayerGuess(options: {
  joinedRoomCode: Ref<string | null>;
  currentRoundId: Ref<string | null>;
  playerSessionId: string;
  status: Ref<RoomStatus>;
  hasSolvedCurrentSong: Ref<boolean>;
}) {
  const guessInput = ref('');
  const submittingGuess = ref(false);
  const rejectedFeedback = ref<GuessRejectedFeedback | null>(null);
  const cooldownTotalMs = ref(1000);
  const cooldownRemainingMs = ref(0);

  let cooldownTimerId: ReturnType<typeof setInterval> | null = null;
  let cooldownEndsAtMs = 0;
  let lastSubmittedGuess = '';

  function stopCooldownTimer(): void {
    if (cooldownTimerId !== null) {
      clearInterval(cooldownTimerId);
      cooldownTimerId = null;
    }
    cooldownRemainingMs.value = 0;
  }

  function startCooldown(ms: number): void {
    stopCooldownTimer();
    if (ms <= 0) {
      return;
    }
    cooldownTotalMs.value = ms;
    cooldownRemainingMs.value = ms;
    cooldownEndsAtMs = Date.now() + ms;
    cooldownTimerId = setInterval(() => {
      const remaining = Math.max(0, cooldownEndsAtMs - Date.now());
      cooldownRemainingMs.value = remaining;
      if (remaining <= 0) {
        stopCooldownTimer();
      }
    }, COOLDOWN_TICK_MS);
  }

  const cooldownPercent = computed(() => {
    if (cooldownTotalMs.value <= 0 || cooldownRemainingMs.value <= 0) {
      return 0;
    }
    return Math.min(
      100,
      Math.max(0, Math.round((cooldownRemainingMs.value / cooldownTotalMs.value) * 100)),
    );
  });

  const canSubmitGuess = computed(
    () =>
      options.status.value === RoomStatus.Playing &&
      !options.hasSolvedCurrentSong.value &&
      cooldownRemainingMs.value <= 0 &&
      !submittingGuess.value &&
      Boolean(options.currentRoundId.value) &&
      guessInput.value.trim().length > 0,
  );

  async function submitGuess(): Promise<void> {
    if (!options.joinedRoomCode.value || !options.currentRoundId.value || !canSubmitGuess.value) {
      return;
    }
    const text = guessInput.value.trim();
    if (!text) {
      return;
    }

    submittingGuess.value = true;
    rejectedFeedback.value = null;
    lastSubmittedGuess = text;

    try {
      await gameHubClient.player.submitGuess(
        options.joinedRoomCode.value,
        options.playerSessionId,
        options.currentRoundId.value,
        text,
      );
    } catch (err) {
      rejectedFeedback.value = {
        roundId: options.currentRoundId.value,
        reason: err instanceof Error ? err.message : 'Failed to submit guess.',
        cooldownMs: 0,
      };
    } finally {
      submittingGuess.value = false;
    }
  }

  const unsubAccepted = gameHubClient.on('GuessAccepted', (roundId) => {
    if (options.currentRoundId.value && roundId !== options.currentRoundId.value) {
      return;
    }
    rejectedFeedback.value = null;
    if (guessInput.value.trim() === lastSubmittedGuess) {
      guessInput.value = '';
    }
    lastSubmittedGuess = '';
    stopCooldownTimer();
  });

  const unsubRejected = gameHubClient.on('GuessRejected', (roundId, reason, cooldownMs) => {
    if (options.currentRoundId.value && roundId !== options.currentRoundId.value) {
      return;
    }
    rejectedFeedback.value = { roundId, reason, cooldownMs };
    if (cooldownMs > 0) {
      startCooldown(cooldownMs);
    }
  });

  const unsubResumed = gameHubClient.on('RoundResumed', (roundId) => {
    if (!options.currentRoundId.value || roundId === options.currentRoundId.value) {
      rejectedFeedback.value = null;
    }
  });

  watch(
    () => options.currentRoundId.value,
    () => {
      guessInput.value = '';
      rejectedFeedback.value = null;
      stopCooldownTimer();
    },
  );

  onScopeDispose(() => {
    stopCooldownTimer();
    unsubAccepted();
    unsubRejected();
    unsubResumed();
  });

  return {
    guessInput,
    submittingGuess,
    rejectedFeedback,
    cooldownRemainingMs,
    cooldownPercent,
    canSubmitGuess,
    submitGuess,
  };
}
