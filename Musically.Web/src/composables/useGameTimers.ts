import { onScopeDispose, ref, type Ref } from 'vue';
import { RoomStatus } from '@/types/game';
import { DEFAULT_ROUND_DURATION_MS } from '@/utils/maskUtils';

const UI_TICK_MS = 250;

export function useRoundElapsedTimer(
  status: Ref<RoomStatus>,
  elapsedMs: Ref<number>,
  durationMs: Ref<number>,
) {
  let timerId: ReturnType<typeof setInterval> | null = null;
  let lastTickAtMs = 0;

  function stopUiTimer(): void {
    if (timerId !== null) {
      clearInterval(timerId);
      timerId = null;
    }
  }

  function startUiTimer(): void {
    stopUiTimer();
    lastTickAtMs = Date.now();
    timerId = setInterval(() => {
      if (status.value !== RoomStatus.Playing) {
        return;
      }
      const now = Date.now();
      const delta = Math.max(0, now - lastTickAtMs);
      lastTickAtMs = now;
      const limit = durationMs.value || DEFAULT_ROUND_DURATION_MS;
      elapsedMs.value = Math.min(limit, elapsedMs.value + delta);
    }, UI_TICK_MS);
  }

  onScopeDispose(stopUiTimer);

  return {
    startUiTimer,
    stopUiTimer,
  };
}

export function useSummaryCountdown(
  isSummaryActive: Ref<boolean>,
  autoAdvanceEnabled: Ref<boolean>,
  summaryDurationMs: Ref<number>,
) {
  const summaryRemainingMs = ref(0);
  let timerId: ReturnType<typeof setInterval> | null = null;
  let lastTickAtMs = 0;

  function stopSummaryTimer(): void {
    if (timerId !== null) {
      clearInterval(timerId);
      timerId = null;
    }
  }

  function startSummaryCountdown(revealLeadMs = 0): void {
    stopSummaryTimer();
    if (!autoAdvanceEnabled.value) {
      summaryRemainingMs.value = 0;
      return;
    }

    summaryRemainingMs.value = Math.max(0, revealLeadMs) + summaryDurationMs.value;
    lastTickAtMs = Date.now();
    timerId = setInterval(() => {
      if (!isSummaryActive.value || !autoAdvanceEnabled.value) {
        stopSummaryTimer();
        return;
      }
      const now = Date.now();
      const delta = Math.max(0, now - lastTickAtMs);
      lastTickAtMs = now;
      summaryRemainingMs.value = Math.max(0, summaryRemainingMs.value - delta);
    }, UI_TICK_MS);
  }

  onScopeDispose(stopSummaryTimer);

  return {
    summaryRemainingMs,
    startSummaryCountdown,
    stopSummaryTimer,
  };
}
