import { shallowRef, type Ref } from 'vue';
import type { RouteLocationNormalizedLoaded, Router } from 'vue-router';
import type { GameHubClient } from '@/services/gameHubClient';
import type { useAuthStore } from '@/stores/useAuthStore';
import {
  type MatchEventSettingsDto,
  type MusicProviderType,
  type RoomOptionsDto,
  type RoomRoundPlanDto,
  RoomStatus,
  type RoomSyncSnapshotDto,
  type RoundConfigInputDto,
  type ScoringMode,
} from '@/types/game';
import {
  clampGameRounds,
  clampSongsPerRound,
  clampSummaryDurationMs,
  DEFAULT_SONGS_PER_ROUND,
} from '@/utils/maskUtils';
import { clampRevealIntervalMs, DEFAULT_REVEAL_INTERVAL_MS } from '@/utils/scoreboardReveal';
import {
  clearDisplayToken,
  clearHostToken,
  getHostToken,
  normalizeRoomCode,
  setHostToken,
} from '@/utils/sessionStorage';

type AuthStore = ReturnType<typeof useAuthStore>;

export interface CreateGameRoomPayload {
  hostName: string;
  totalRounds: number;
  songsPerRound: number;
  scoringMode: ScoringMode;
  providerType: MusicProviderType;
  externalPlaylistId: string | null;
  roundConfigs: RoundConfigInputDto[] | null;
  autoAdvance: boolean;
  summaryDurationMs: number;
  endSongEarlyEnabled?: boolean;
  scoreboardRevealIntervalMs?: number;
  replaceExistingRoom?: boolean;
  roomOptions?: RoomOptionsDto;
  matchSettings?: MatchEventSettingsDto;
  leagueId?: string | null;
  countsTowardStandings?: boolean;
}

export interface ActiveHostConflict {
  roomCode: string;
  status?: RoomStatus;
  hasLiveConnection?: boolean;
  message: string;
  payload: CreateGameRoomPayload | null;
}

export interface HostRoomLifecycleDeps {
  hub: GameHubClient;
  route: RouteLocationNormalizedLoaded;
  router: Router;
  authStore: AuthStore;
  hostToken: Ref<string | null>;
  roundPlans: Ref<RoomRoundPlanDto[]>;
  busyAction: Ref<boolean>;
  errorMessage: Ref<string | null>;
  live: {
    roomCode: Ref<string | null>;
    status: Ref<RoomStatus>;
    totalRounds: Ref<number>;
    songsPerRound: Ref<number>;
    effectiveSongsInRound: Ref<number>;
    scoringMode: Ref<ScoringMode>;
    activePlayerCount: Ref<number>;
    isSummaryStage: Ref<boolean>;
    applyCommonSnapshot: (
      snapshot: RoomSyncSnapshotDto,
      scoreboards?: {
        roundSummary: Ref<{
          roundId: string;
          title: string;
          artist: string;
          albumArtUrl: string | null;
          leaderboard: import('@/types/game').PlayerSummaryDto[];
        } | null>;
        applySummaryDetails: (
          summary: import('@/types/game').SummaryDetailsDto | null | undefined,
        ) => void;
        clearScoreboards: () => void;
      },
    ) => void;
    resetLiveState: () => void;
  };
  audio: {
    playbackProvider: Ref<MusicProviderType>;
    syncFromSnapshot: (snapshot: RoomSyncSnapshotDto) => void;
    refreshOutputDevices: () => Promise<void>;
    resetAudio: () => void;
  };
  lobby: {
    resetLobbyRoster: () => void;
  };
  scoreboards: {
    roundSummary: Ref<{
      roundId: string;
      title: string;
      artist: string;
      albumArtUrl: string | null;
      leaderboard: import('@/types/game').PlayerSummaryDto[];
    } | null>;
    applySummaryDetails: (
      details: import('@/types/game').SummaryDetailsDto | null | undefined,
    ) => void;
    clearScoreboards: () => void;
    fetchFullScoreboards: () => Promise<void>;
  };
  roomOptions: {
    initializeCreatedOptions: (
      autoAdvance: boolean,
      clampedSummaryMs: number,
      endSongEarly: boolean,
      revealIntervalMs: number,
      fullOptions?: RoomOptionsDto,
    ) => void;
    applyRoomOptions: (options: RoomOptionsDto) => void;
  };
  summary: {
    hostActiveSong: Ref<import('@/types/game').HostActiveSongDto | null>;
    hostUpNextSong: Ref<import('@/types/game').HostUpNextSongDto | null>;
    scoreboardRevealed: Ref<boolean>;
    showJoinQrOverlay: Ref<boolean>;
    displayConnectionCount: Ref<number>;
    startSummaryCountdown: (elapsedMs?: number) => void;
    stopSummaryTimer: () => void;
    resetSummaryState: () => void;
  };
  stageLink: {
    applyDisplayToken: (code: string, token: string | null) => void;
    ensureDisplayToken: () => Promise<string | null>;
    resetStageLink: () => void;
  };
  startUiTimer: () => void;
  stopUiTimer: () => void;
  stopAllTimers: () => void;
}

/**
 * Owns Host room lifecycle operations: snapshot hydration, room creation, rejoin/token
 * recovery from route params, and play-again workspace teardown.
 */
export function useHostRoomLifecycle(deps: HostRoomLifecycleDeps) {
  let autoJoinAttemptedForParam: string | null = null;
  let checkingActiveRoom = false;
  const activeHostConflict = shallowRef<ActiveHostConflict | null>(null);

  function clearActiveHostConflict(): void {
    activeHostConflict.value = null;
  }

  function parseActiveHostConflict(
    err: unknown,
    payload: CreateGameRoomPayload,
  ): ActiveHostConflict | null {
    const raw = err instanceof Error ? err.message : String(err);
    const match = /ACTIVE_HOST_ROOM:([A-Za-z0-9]+):([\s\S]+)/.exec(raw);
    if (!match) {
      return null;
    }

    const roomCode = normalizeRoomCode(match[1] ?? '');
    if (!roomCode) {
      return null;
    }

    return {
      roomCode,
      message: (match[2] ?? '').trim() || `You already have an active room (${roomCode}).`,
      payload,
    };
  }

  function applySnapshot(snapshot: RoomSyncSnapshotDto): void {
    if (deps.live.roomCode.value !== snapshot.roomCode) {
      deps.lobby.resetLobbyRoster();
    }

    deps.live.applyCommonSnapshot(snapshot, deps.scoreboards);
    deps.live.songsPerRound.value = snapshot.songsPerRound ?? DEFAULT_SONGS_PER_ROUND;
    if (snapshot.roundPlans) {
      deps.roundPlans.value = snapshot.roundPlans;
    }

    deps.summary.hostActiveSong.value =
      snapshot.status === RoomStatus.Lobby || snapshot.status === RoomStatus.Finished
        ? null
        : (snapshot.hostActiveSong ?? deps.summary.hostActiveSong.value);
    deps.summary.hostUpNextSong.value =
      snapshot.status === RoomStatus.Finished
        ? null
        : (snapshot.hostUpNextSong ?? null);
    deps.live.activePlayerCount.value = Math.max(
      deps.live.activePlayerCount.value,
      snapshot.topPlayers.length,
    );
    deps.summary.scoreboardRevealed.value = Boolean(snapshot.scoreboardRevealCompleted);
    deps.summary.showJoinQrOverlay.value = Boolean(snapshot.showJoinQrOverlay);
    deps.summary.displayConnectionCount.value = snapshot.displayConnectionCount ?? 0;
    if (snapshot.roomOptions) {
      deps.roomOptions.applyRoomOptions(snapshot.roomOptions);
    }

    deps.stageLink.applyDisplayToken(snapshot.roomCode, null);
    deps.audio.syncFromSnapshot(snapshot);
    void deps.audio.refreshOutputDevices();

    if (snapshot.status === RoomStatus.Playing) {
      deps.startUiTimer();
    } else if (
      snapshot.status === RoomStatus.Paused ||
      snapshot.status === RoomStatus.Buffering
    ) {
      deps.stopUiTimer();
      deps.summary.stopSummaryTimer();
    } else if (deps.live.isSummaryStage.value) {
      deps.stopUiTimer();
      if (deps.summary.scoreboardRevealed.value) {
        deps.summary.startSummaryCountdown(0);
      } else {
        deps.summary.stopSummaryTimer();
      }
      void deps.scoreboards.fetchFullScoreboards();
    } else if (snapshot.status === RoomStatus.Finished) {
      deps.stopUiTimer();
      deps.summary.stopSummaryTimer();
      void deps.scoreboards.fetchFullScoreboards();
    }
  }

  async function rejoinOrRecoverRoom(targetCode: string): Promise<void> {
    const normalized = normalizeRoomCode(targetCode);
    if (!normalized) {
      deps.errorMessage.value = 'Enter a valid room code.';
      return;
    }

    deps.busyAction.value = true;
    deps.errorMessage.value = null;

    try {
      const existingToken = getHostToken(normalized);
      if (existingToken) {
        try {
          deps.hostToken.value = existingToken;
          deps.live.roomCode.value = normalized;
          await deps.hub.host.joinRoomAsHost(normalized, existingToken);
          void deps.stageLink.ensureDisplayToken();
          return;
        } catch {
          clearHostToken(normalized);
        }
      }

      const recovered = await deps.hub.host.recoverHostToken(normalized);
      setHostToken(recovered.roomCode, recovered.hostToken);
      deps.hostToken.value = recovered.hostToken;
      deps.live.roomCode.value = recovered.roomCode;
      void deps.stageLink.ensureDisplayToken();
      await deps.router.replace({ name: 'host', params: { roomCode: recovered.roomCode } });
    } catch (err) {
      deps.errorMessage.value =
        err instanceof Error ? err.message : 'Could not rejoin or recover room.';
      deps.live.roomCode.value = null;
      deps.hostToken.value = null;
    } finally {
      deps.busyAction.value = false;
    }
  }

  async function createGameRoom(payload: CreateGameRoomPayload): Promise<void> {
    if (!deps.authStore.isAuthenticated) {
      deps.authStore.login(deps.route.fullPath || '/host');
      return;
    }

    deps.busyAction.value = true;
    deps.errorMessage.value = null;
    activeHostConflict.value = null;

    try {
      const clampedRounds = clampGameRounds(payload.totalRounds);
      const clampedSongs = clampSongsPerRound(payload.songsPerRound);
      const clampedSummaryMs = clampSummaryDurationMs(payload.summaryDurationMs);
      const nextEndSongEarly = payload.endSongEarlyEnabled ?? true;
      const nextRevealIntervalMs = clampRevealIntervalMs(payload.scoreboardRevealIntervalMs);
      deps.roomOptions.initializeCreatedOptions(
        payload.autoAdvance,
        clampedSummaryMs,
        nextEndSongEarly,
        nextRevealIntervalMs,
        payload.roomOptions,
      );

      const optionsToSend = payload.roomOptions
        ? {
            ...payload.roomOptions,
            scoring: { ...payload.roomOptions.scoring, scoringMode: payload.scoringMode },
            autoAdvanceEnabled: payload.autoAdvance,
            summaryDurationMs: clampedSummaryMs,
            scoreboardRevealIntervalMs: nextRevealIntervalMs,
          }
        : null;

      const matchSettingsToSend = payload.leagueId
        ? {
            ...(payload.matchSettings ?? {
              competitionFormat: 0,
              maxTeamSize: 6,
              allowTeamCreationInLobby: true,
              requireTeamCode: false,
              eventTitle: null,
              requireRegisteredAccount: false,
              showTeamMembersOnStage: true,
            }),
            leagueId: payload.leagueId,
            countsTowardStandings: payload.countsTowardStandings ?? true,
          }
        : (payload.matchSettings ?? null);

      const created = payload.replaceExistingRoom
        ? await deps.hub.host.createGameRoom(
            payload.hostName,
            clampedRounds,
            clampedSongs,
            payload.providerType,
            payload.externalPlaylistId,
            payload.roundConfigs,
            payload.scoringMode,
            true,
            optionsToSend,
            matchSettingsToSend,
          )
        : await deps.hub.host.createGameRoom(
            payload.hostName,
            clampedRounds,
            clampedSongs,
            payload.providerType,
            payload.externalPlaylistId,
            payload.roundConfigs,
            payload.scoringMode,
            false,
            optionsToSend,
            matchSettingsToSend,
          );

      setHostToken(created.roomCode, created.hostToken);
      deps.live.resetLiveState();
      deps.live.roomCode.value = created.roomCode;
      deps.hostToken.value = created.hostToken;
      deps.stageLink.applyDisplayToken(created.roomCode, created.displayToken ?? null);
      if (!created.displayToken) {
        void deps.stageLink.ensureDisplayToken();
      }
      deps.live.totalRounds.value = clampedRounds;
      deps.live.songsPerRound.value = clampedSongs;
      deps.live.effectiveSongsInRound.value = clampedSongs;
      deps.live.scoringMode.value = payload.scoringMode;
      deps.audio.playbackProvider.value = payload.providerType;
      deps.summary.resetSummaryState();
      deps.lobby.resetLobbyRoster();
      deps.scoreboards.clearScoreboards();
      void deps.audio.refreshOutputDevices();

      if (
        !optionsToSend &&
        (payload.autoAdvance ||
          !nextEndSongEarly ||
          nextRevealIntervalMs !== DEFAULT_REVEAL_INTERVAL_MS)
      ) {
        await deps.hub.options.updateRoomOptions(created.roomCode, created.hostToken, {
          autoAdvanceEnabled: payload.autoAdvance,
          summaryDurationMs: clampedSummaryMs,
          scoreboardRevealIntervalMs: nextRevealIntervalMs,
        });
      }

      await deps.router.replace({ name: 'host', params: { roomCode: created.roomCode } });
    } catch (err) {
      const conflict = parseActiveHostConflict(err, payload);
      if (conflict) {
        activeHostConflict.value = conflict;
      } else {
        deps.errorMessage.value = err instanceof Error ? err.message : 'Unable to create room.';
      }
    } finally {
      deps.busyAction.value = false;
    }
  }

  async function checkActiveHostRoom(): Promise<void> {
    if (
      !deps.authStore.initialized ||
      !deps.authStore.isAuthenticated ||
      deps.live.roomCode.value ||
      checkingActiveRoom
    ) {
      return;
    }

    const rawParam =
      typeof deps.route.params.roomCode === 'string' ? deps.route.params.roomCode : '';
    if (normalizeRoomCode(rawParam)) {
      return;
    }

    checkingActiveRoom = true;
    try {
      const active = await deps.hub.host.getActiveHostRoom();
      if (active && !deps.live.roomCode.value) {
        activeHostConflict.value = {
          roomCode: active.roomCode,
          status: active.status,
          hasLiveConnection: active.hasLiveConnection,
          message: active.hasLiveConnection
            ? `Room ${active.roomCode} is currently open in another tab or window.`
            : `You have an open room (${active.roomCode}) ready to rejoin.`,
          payload: null,
        };
      }
    } catch {
      // Non-blocking background check on /host load; CreateGameRoom still enforces server guard.
    } finally {
      checkingActiveRoom = false;
    }
  }

  async function replaceConflictRoomAndCreate(): Promise<void> {
    const conflict = activeHostConflict.value;
    if (!conflict) {
      return;
    }

    if (conflict.payload) {
      await createGameRoom({
        ...conflict.payload,
        replaceExistingRoom: true,
      });
      return;
    }

    deps.busyAction.value = true;
    deps.errorMessage.value = null;
    try {
      await deps.hub.host.closeOpenHostRoom(conflict.roomCode);
      clearHostToken(conflict.roomCode);
      clearDisplayToken(conflict.roomCode);
      activeHostConflict.value = null;
    } catch (err) {
      deps.errorMessage.value =
        err instanceof Error ? err.message : `Unable to close room ${conflict.roomCode}.`;
    } finally {
      deps.busyAction.value = false;
    }
  }

  async function openConflictRoom(): Promise<void> {
    const conflict = activeHostConflict.value;
    if (!conflict) {
      return;
    }

    activeHostConflict.value = null;
    await rejoinOrRecoverRoom(conflict.roomCode);
  }

  function handlePlayAgain(): void {
    deps.stopAllTimers();
    deps.audio.resetAudio();

    if (deps.live.roomCode.value) {
      clearHostToken(deps.live.roomCode.value);
      clearDisplayToken(deps.live.roomCode.value);
    }

    deps.hostToken.value = null;
    deps.roundPlans.value = [];
    deps.live.resetLiveState();
    deps.stageLink.resetStageLink();
    deps.summary.resetSummaryState();
    deps.lobby.resetLobbyRoster();
    deps.scoreboards.clearScoreboards();
    deps.errorMessage.value = null;
    activeHostConflict.value = null;
    autoJoinAttemptedForParam = null;

    void deps.router.replace({ name: 'host' });
  }

  async function maybeRecoverRouteRoom(): Promise<void> {
    if (!deps.authStore.initialized || !deps.authStore.isAuthenticated) {
      return;
    }
    const rawParam =
      typeof deps.route.params.roomCode === 'string' ? deps.route.params.roomCode : '';
    const paramCode = normalizeRoomCode(rawParam);
    if (
      paramCode &&
      paramCode !== deps.live.roomCode.value &&
      autoJoinAttemptedForParam !== paramCode
    ) {
      autoJoinAttemptedForParam = paramCode;
      await rejoinOrRecoverRoom(paramCode);
      return;
    }

    if (!paramCode && !deps.live.roomCode.value && !activeHostConflict.value) {
      await checkActiveHostRoom();
    }
  }

  return {
    activeHostConflict,
    applySnapshot,
    checkActiveHostRoom,
    clearActiveHostConflict,
    openConflictRoom,
    replaceConflictRoomAndCreate,
    rejoinOrRecoverRoom,
    createGameRoom,
    handlePlayAgain,
    maybeRecoverRouteRoom,
  };
}
