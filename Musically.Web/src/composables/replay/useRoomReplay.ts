import { computed, getCurrentInstance, onUnmounted, readonly, shallowRef, watch, type Ref } from 'vue';
import { fetchRoomReplay } from '@/services/replayApi';
import type { GameTapeReplayDto, GameTapeRoundDto, ReplaySpeedMultiplier } from '@/types/replay';
import {
  buildReplayMarkers,
  buildReplaySegments,
  clampPlayheadMs,
  countPlayedRounds,
  deriveReplayFrame,
} from '@/utils/replayFrame';

export const REPLAY_TICK_INTERVAL_MS = 100;
export const REPLAY_SPEED_OPTIONS: readonly ReplaySpeedMultiplier[] = [1, 2, 4];

export function useRoomReplay(roomCode: Readonly<Ref<string>>, initialAutoLoad = true) {
  const replay = shallowRef<GameTapeReplayDto | null>(null);
  const loading = shallowRef(false);
  const loadState = shallowRef<'idle' | 'ok' | 'not_finished' | 'not_found' | 'unavailable' | 'error'>('idle');
  const errorMessage = shallowRef<string | null>(null);
  const activeRoomStatus = shallowRef<string | null>(null);
  const playheadMs = shallowRef(0);
  const isPlaying = shallowRef(false);
  const speed = shallowRef<ReplaySpeedMultiplier>(1);

  let timerHandle: ReturnType<typeof setInterval> | null = null;
  let activeFetchController: AbortController | null = null;

  const totalDurationMs = computed(() => replay.value?.totalReplayDurationMs ?? 0);
  const playedRoundsCount = computed(() =>
    replay.value ? countPlayedRounds(replay.value) : 0,
  );
  const frame = computed(() =>
    replay.value ? deriveReplayFrame(replay.value, playheadMs.value) : null,
  );
  const segments = computed(() => (replay.value ? buildReplaySegments(replay.value) : []));
  const markers = computed(() => (replay.value ? buildReplayMarkers(replay.value) : []));
  const progressPercent = computed(() => {
    const total = totalDurationMs.value;
    if (total <= 0) {
      return 0;
    }

    return Math.min(100, Math.max(0, (playheadMs.value / total) * 100));
  });

  function stopTimer(): void {
    if (timerHandle !== null) {
      clearInterval(timerHandle);
      timerHandle = null;
    }
    isPlaying.value = false;
  }

  function advanceTick(): void {
    const total = totalDurationMs.value;
    if (total <= 0) {
      stopTimer();
      return;
    }

    const next = clampPlayheadMs(playheadMs.value + REPLAY_TICK_INTERVAL_MS * speed.value, total);
    playheadMs.value = next;
    if (next >= total) {
      stopTimer();
    }
  }

  function startPlayback(): void {
    if (!replay.value || totalDurationMs.value <= 0) {
      return;
    }

    if (playheadMs.value >= totalDurationMs.value) {
      playheadMs.value = 0;
    }

    if (timerHandle !== null) {
      clearInterval(timerHandle);
    }

    isPlaying.value = true;
    timerHandle = setInterval(advanceTick, REPLAY_TICK_INTERVAL_MS);
  }

  function togglePlay(): void {
    if (isPlaying.value) {
      stopTimer();
    } else {
      startPlayback();
    }
  }

  function setSpeed(nextSpeed: ReplaySpeedMultiplier): void {
    speed.value = nextSpeed;
  }

  function seekTo(ms: number): void {
    playheadMs.value = clampPlayheadMs(ms, totalDurationMs.value);
    if (playheadMs.value >= totalDurationMs.value) {
      stopTimer();
    }
  }

  function jumpToRound(round: Pick<GameTapeRoundDto, 'startReplayOffsetMs'>): void {
    seekTo(round.startReplayOffsetMs);
  }

  async function loadReplay(targetCode = roomCode.value): Promise<void> {
    stopTimer();
    activeFetchController?.abort();
    const controller = new AbortController();
    activeFetchController = controller;

    loading.value = true;
    errorMessage.value = null;
    activeRoomStatus.value = null;

    try {
      const outcome = await fetchRoomReplay(targetCode, controller.signal);
      if (controller.signal.aborted) {
        return;
      }

      if (outcome.status === 'ok') {
        replay.value = outcome.replay;
        loadState.value = 'ok';
        playheadMs.value = 0;
        return;
      }

      replay.value = null;
      loadState.value = outcome.status;
      errorMessage.value = outcome.message;
      if (outcome.status === 'not_finished') {
        activeRoomStatus.value = outcome.roomStatus ?? null;
      }
    } catch (err) {
      if (err instanceof DOMException && err.name === 'AbortError') {
        return;
      }

      replay.value = null;
      loadState.value = 'error';
      errorMessage.value = 'Failed to load replay.';
    } finally {
      if (!controller.signal.aborted) {
        loading.value = false;
      }
    }
  }

  if (initialAutoLoad) {
    watch(
      roomCode,
      (code) => {
        if (code.trim()) {
          void loadReplay(code);
        }
      },
      { immediate: true },
    );
  }

  if (getCurrentInstance()) {
    onUnmounted(() => {
      stopTimer();
      activeFetchController?.abort();
    });
  }

  return {
    replay: readonly(replay),
    loading: readonly(loading),
    loadState: readonly(loadState),
    errorMessage: readonly(errorMessage),
    activeRoomStatus: readonly(activeRoomStatus),
    playheadMs: readonly(playheadMs),
    totalDurationMs,
    progressPercent,
    isPlaying: readonly(isPlaying),
    speed: readonly(speed),
    playedRoundsCount,
    frame,
    segments,
    markers,
    togglePlay,
    setSpeed,
    seekTo,
    jumpToRound,
    stopPlayback: stopTimer,
    reload: () => loadReplay(),
  };
}
