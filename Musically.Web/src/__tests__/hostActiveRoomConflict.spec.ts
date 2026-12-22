import { createPinia, setActivePinia } from 'pinia';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ref } from 'vue';
import type { RouteLocationNormalizedLoaded, Router } from 'vue-router';
import { MemoryStorage } from '@/__tests__/helpers/memoryStorage';
import {
  createAuthenticatedHostPinia,
  renderViewWithExposed,
} from '@/__tests__/helpers/ssrRenderHelpers';
import { useHostRoomOptions } from '@/composables/host/useHostRoomOptions';
import {
  type ActiveHostConflict,
  useHostRoomLifecycle,
} from '@/composables/host/useHostRoomLifecycle';
import { useRoomLiveState } from '@/composables/useRoomLiveState';
import { gameHubClient } from '@/services/gameHubClient';
import { RoomStatus, ScoringMode } from '@/types/game';
import HostView from '@/views/HostView.vue';

function createRoomLifecycleForTest() {
  const { activeAuth: authStore } = createAuthenticatedHostPinia();

  const replace = vi.fn().mockResolvedValue(undefined);
  const router = { replace } as unknown as Router;
  const route = { params: {}, fullPath: '/host', query: {} } as unknown as RouteLocationNormalizedLoaded;
  const hostToken = ref<string | null>(null);
  const roundPlans = ref([]);
  const busyAction = ref(false);
  const errorMessage = ref<string | null>(null);
  const live = useRoomLiveState();
  const roomOptions = useHostRoomOptions({
    hub: gameHubClient,
    roomCode: live.roomCode,
    scoringMode: live.scoringMode,
    requireHostToken: () => hostToken.value ?? '',
    setErrorMessage: (msg) => {
      errorMessage.value = msg;
    },
  });

  const lifecycle = useHostRoomLifecycle({
    hub: gameHubClient,
    route,
    router,
    authStore,
    hostToken,
    roundPlans,
    busyAction,
    errorMessage,
    live: {
      roomCode: live.roomCode,
      status: live.status,
      roundNumber: live.roundNumber,
      totalRounds: live.totalRounds,
      gameRoundNumber: live.gameRoundNumber,
      songsPerRound: live.songsPerRound,
      songNumber: live.songNumber,
      effectiveSongsInRound: live.effectiveSongsInRound,
      roundPlaylistName: live.roundPlaylistName,
      scoringMode: live.scoringMode,
      activePlayerCount: live.activePlayerCount,
      topPlayers: live.topPlayers,
      resetLiveState: live.resetLiveState,
      setStatus: live.setStatus,
      setMasks: live.setMasks,
    },
    audio: {
      playbackProvider: ref('local'),
      resetAudio: vi.fn(),
      restoreVolumeFromStorage: vi.fn(),
      refreshOutputDevices: vi.fn().mockResolvedValue(undefined),
    },
    stageLink: {
      applyDisplayToken: vi.fn(),
      ensureDisplayToken: vi.fn().mockResolvedValue(undefined),
      resetStageLink: vi.fn(),
    },
    summary: {
      hostActiveSong: ref(null),
      resetSummaryState: vi.fn(),
    },
    lobby: {
      resetLobbyRoster: vi.fn(),
      loadLobbyPlayersPage: vi.fn().mockResolvedValue(undefined),
    },
    scoreboards: {
      clearScoreboards: vi.fn(),
      refreshScoreboards: vi.fn().mockResolvedValue(undefined),
    },
    roomOptions,
    stopAllTimers: vi.fn(),
  });

  return { lifecycle, errorMessage, router, replace };
}

describe('Host active room conflict prompt', () => {
  beforeEach(() => {
    setActivePinia(createPinia());
    vi.stubGlobal('localStorage', new MemoryStorage());
    vi.stubGlobal('sessionStorage', new MemoryStorage());
  });

  afterEach(() => {
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
  });

  it('captures ACTIVE_HOST_ROOM error into conflict banner state and retries with replaceExistingRoom=true', async () => {
    const { lifecycle, errorMessage, replace } = createRoomLifecycleForTest();
    const createSpy = vi
      .spyOn(gameHubClient.host, 'createGameRoom')
      .mockRejectedValueOnce(
        new Error('HubException: ACTIVE_HOST_ROOM:ABCD:You already have an active room (ABCD).'),
      )
      .mockResolvedValueOnce({
        roomCode: 'WXYZ',
        hostToken: 'tok-wxyz',
        displayToken: 'disp-wxyz',
      });

    await lifecycle.createGameRoom({
      hostName: 'DJ Host',
      totalRounds: 5,
      songsPerRound: 2,
      scoringMode: ScoringMode.Absolute,
      providerType: 'local',
      externalPlaylistId: null,
      roundConfigs: null,
      autoAdvance: false,
      summaryDurationMs: 6000,
    });

    expect(errorMessage.value).toBeNull();
    expect(lifecycle.activeHostConflict.value).toMatchObject({
      roomCode: 'ABCD',
      message: 'You already have an active room (ABCD).',
    });

    await lifecycle.replaceConflictRoomAndCreate();

    expect(createSpy).toHaveBeenCalledTimes(2);
    expect(createSpy).toHaveBeenLastCalledWith(
      'DJ Host',
      5,
      2,
      'local',
      null,
      null,
      ScoringMode.Absolute,
      true,
      null,
      null,
    );
    expect(lifecycle.activeHostConflict.value).toBeNull();
    expect(replace).toHaveBeenCalledWith({ name: 'host', params: { roomCode: 'WXYZ' } });
  });

  it('proactively checks active open room on /host load and closes it via closeOpenHostRoom', async () => {
    const { lifecycle } = createRoomLifecycleForTest();
    const getSpy = vi.spyOn(gameHubClient.host, 'getActiveHostRoom').mockResolvedValueOnce({
      roomCode: 'EFGH',
      status: RoomStatus.Paused,
      hasLiveConnection: false,
    });
    const closeSpy = vi.spyOn(gameHubClient.host, 'closeOpenHostRoom').mockResolvedValueOnce(undefined);

    await lifecycle.maybeRecoverRouteRoom();

    expect(getSpy).toHaveBeenCalledTimes(1);
    expect(lifecycle.activeHostConflict.value).toMatchObject({
      roomCode: 'EFGH',
      status: RoomStatus.Paused,
      hasLiveConnection: false,
      payload: null,
    });

    await lifecycle.replaceConflictRoomAndCreate();

    expect(closeSpy).toHaveBeenCalledWith('EFGH');
    expect(lifecycle.activeHostConflict.value).toBeNull();
  });

  it('renders HostActiveRoomConflictBanner with Close Room on proactive check vs End Existing Room on create conflict', async () => {
    const proactive = await renderViewWithExposed<{
      roomCode: { value: string | null };
      activeHostConflict: { value: ActiveHostConflict | null };
    }>(
      HostView,
      '/host',
      (inst) => {
        inst.roomCode.value = null;
        inst.activeHostConflict.value = {
          roomCode: 'EFGH',
          message: 'You have an open room (EFGH) ready to rejoin.',
          payload: null,
        };
      },
      { authenticateHost: true },
    );

    expect(proactive.html).toContain('Active Room EFGH Found');
    expect(proactive.html).toContain('Open Room EFGH');
    expect(proactive.html).toContain('Close Room EFGH');
    const view = await renderViewWithExposed<{
      roomCode: { value: string | null };
      activeHostConflict: { value: ActiveHostConflict | null };
    }>(
      HostView,
      '/host',
      (inst) => {
        inst.roomCode.value = null;
        inst.activeHostConflict.value = {
          roomCode: 'ABCD',
          message: 'You already have an active room (ABCD).',
          payload: {
            hostName: 'DJ Host',
            totalRounds: 5,
            songsPerRound: 2,
            scoringMode: ScoringMode.Absolute,
            providerType: 'local',
            externalPlaylistId: null,
            roundConfigs: null,
            autoAdvance: false,
            summaryDurationMs: 6000,
          },
        };
      },
      { authenticateHost: true },
    );

    expect(view.html).toContain('Active Room ABCD Found');
    expect(view.html).toContain('Open Room ABCD');
    expect(view.html).toContain('End Existing Room &amp; Create New');
  });
});
