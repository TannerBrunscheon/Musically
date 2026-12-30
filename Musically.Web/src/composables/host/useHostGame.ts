import { computed, onScopeDispose, readonly, shallowRef } from 'vue';
import type { RouteLocationNormalizedLoaded, Router } from 'vue-router';
import type { HostSessionContext } from '@/composables/host/hostSessionContext';
import { attachHostHubListeners } from '@/composables/host/registerHostHubListeners';
import { useHostRoomOptions } from '@/composables/host/useHostRoomOptions';
import {
  type ActiveHostConflict,
  type CreateGameRoomPayload,
  useHostRoomLifecycle,
} from '@/composables/host/useHostRoomLifecycle';
import { useHostSummary } from '@/composables/host/useHostSummary';
import { useHostTransport } from '@/composables/host/useHostTransport';
import { useStageLink } from '@/composables/host/useStageLink';
import { useRoundElapsedTimer } from '@/composables/useGameTimers';
import { useHostAudio } from '@/composables/host/useHostAudio';
import { useLobbyRoster } from '@/composables/useLobbyRoster';
import { useRoomLiveState } from '@/composables/useRoomLiveState';
import { useScoreboards } from '@/composables/useScoreboards';
import { gameHubClient } from '@/services/gameHubClient';
import type { useAuthStore } from '@/stores/useAuthStore';
import {
  DEFAULT_MATCH_EVENT_SETTINGS,
  type MatchEventSettingsDto,
  type RoomRoundPlanDto,
  RoomStatus,
  type RoomTeamDto,
  type RoundThemeConfigDto,
  type ThemeGuessDto,
} from '@/types/game';
import { getHostToken } from '@/utils/sessionStorage';

export type { ActiveHostConflict, CreateGameRoomPayload };

type AuthStore = ReturnType<typeof useAuthStore>;

/**
 * Coordinates cross-capability Host room lifecycle, SignalR fan-out with deterministic owner
 * cleanup, and assembly of the typed `HostSessionContext` provided by `HostView.vue`.
 */
export function useHostGame(
  route: RouteLocationNormalizedLoaded,
  router: Router,
  authStore: AuthStore,
) {
  const hostToken = shallowRef<string | null>(null);
  const roundPlans = shallowRef<RoomRoundPlanDto[]>([]);
  const busyAction = shallowRef(false);
  const errorMessage = shallowRef<string | null>(null);
  const matchSettings = shallowRef<MatchEventSettingsDto>({ ...DEFAULT_MATCH_EVENT_SETTINGS });
  const teams = shallowRef<RoomTeamDto[]>([]);
  const themeGuesses = shallowRef<ThemeGuessDto[]>([]);
  const themeBusy = shallowRef(false);
  const unsubscribers: Array<() => void> = [];

  const live = useRoomLiveState();

  function requireHostToken(): string {
    if (hostToken.value) {
      return hostToken.value;
    }
    if (live.roomCode.value) {
      const stored = getHostToken(live.roomCode.value);
      if (stored) {
        hostToken.value = stored;
        return stored;
      }
    }
    throw new Error('Missing host token. Attempting recovery...');
  }

  const audio = useHostAudio({
    roomCode: live.roomCode,
    status: live.status,
    currentRoundId: live.currentRoundId,
    elapsedMs: live.elapsedMs,
    requireHostToken,
    onError: (msg) => {
      errorMessage.value = msg;
    },
  });

  const lobby = useLobbyRoster(live.roomCode, live.status, live.activePlayerCount);
  const scoreboards = useScoreboards({
    roomCode: live.roomCode,
    status: live.status,
    gameRoundNumber: live.gameRoundNumber,
    roundNumber: live.roundNumber,
    songNumber: live.songNumber,
    topPlayers: live.topPlayers,
    finalStandings: live.finalStandings,
  });

  const { startUiTimer, stopUiTimer } = useRoundElapsedTimer(
    live.status,
    live.elapsedMs,
    live.durationMs,
  );

  const roomOptions = useHostRoomOptions({
    hub: gameHubClient,
    roomCode: live.roomCode,
    scoringMode: live.scoringMode,
    requireHostToken,
    setErrorMessage: (msg) => {
      errorMessage.value = msg;
    },
  });

  const summary = useHostSummary({
    hub: gameHubClient,
    roomCode: live.roomCode,
    status: live.status,
    isSummaryStage: live.isSummaryStage,
    autoAdvanceEnabled: roomOptions.autoAdvanceEnabled,
    summaryDurationMs: roomOptions.summaryDurationMs,
    requireHostToken,
    setBusyAction: (busy) => {
      busyAction.value = busy;
    },
    setErrorMessage: (msg) => {
      errorMessage.value = msg;
    },
  });

  const stageLink = useStageLink({
    hub: gameHubClient,
    roomCode: live.roomCode,
    requireHostToken,
    setBusyAction: (busy) => {
      busyAction.value = busy;
    },
    setErrorMessage: (msg) => {
      errorMessage.value = msg;
    },
  });

  const transport = useHostTransport({
    hub: gameHubClient,
    roomCode: live.roomCode,
    status: live.status,
    currentRoundId: live.currentRoundId,
    isSummaryStage: live.isSummaryStage,
    requireHostToken,
    setBusyAction: (busy) => {
      busyAction.value = busy;
    },
    setErrorMessage: (msg) => {
      errorMessage.value = msg;
    },
    setAudioErrorMessage: (msg) => {
      audio.audioErrorMessage.value = msg;
    },
    unlockFromGesture: audio.unlockFromGesture,
    resumePlayback: audio.resumePlayback,
    syncFromPauseEvent: audio.syncFromPauseEvent,
    fadeOutForNextStep: audio.fadeOutForNextStep,
    startUiTimer,
    stopSummaryTimer: summary.stopSummaryTimer,
  });

  function stopAllTimers(): void {
    audio.stopSyncInterval();
    stopUiTimer();
    summary.stopSummaryTimer();
  }

  const lifecycle = useHostRoomLifecycle({
    hub: gameHubClient,
    route,
    router,
    authStore,
    hostToken,
    roundPlans,
    busyAction,
    errorMessage,
    live,
    audio,
    lobby,
    scoreboards,
    roomOptions,
    summary,
    stageLink,
    startUiTimer,
    stopUiTimer,
    stopAllTimers,
  });

  async function handleUpdateMatchSettings(next: MatchEventSettingsDto): Promise<boolean> {
    if (!live.roomCode.value) {
      matchSettings.value = next;
      return true;
    }
    const token = getHostToken(live.roomCode.value);
    if (!token) {
      errorMessage.value = 'Missing host credentials for this room.';
      return false;
    }
    busyAction.value = true;
    errorMessage.value = null;
    try {
      const updated = await gameHubClient.options.updateMatchSettings(
        live.roomCode.value,
        token,
        next,
      );
      matchSettings.value = updated;
      return true;
    } catch (err) {
      errorMessage.value = err instanceof Error ? err.message : 'Unable to update match settings.';
      return false;
    } finally {
      busyAction.value = false;
    }
  }

  function registerHubListeners(): void {
    unsubscribers.push(
      gameHubClient.on('MatchSettingsUpdated', (settings) => {
        matchSettings.value = settings;
      }),
      gameHubClient.on('RoomTeamsUpdated', (nextTeams) => {
        teams.value = [...nextTeams];
      }),
      gameHubClient.on('RoundThemeUpdated', live.applyRoundThemeUpdated),
      gameHubClient.on('HostThemeGuessesUpdated', (_roundNum, guesses) => {
        themeGuesses.value = [...guesses];
      }),
      ...attachHostHubListeners({
        hub: gameHubClient,
        live,
        audio,
        lobby,
        scoreboards,
        summary,
        roomOptions,
        applySnapshot: (snapshot) => {
          matchSettings.value = snapshot.matchSettings ?? { ...DEFAULT_MATCH_EVENT_SETTINGS };
          teams.value = snapshot.teams ? [...snapshot.teams] : [];
          lifecycle.applySnapshot(snapshot);
        },
        rejoinOrRecoverRoom: lifecycle.rejoinOrRecoverRoom,
        startUiTimer,
        stopUiTimer,
        stopAllTimers,
      }),
    );
  }

  const currentRoundPlan = computed(
    () =>
      roundPlans.value.find((p) => p.gameRoundNumber === (live.gameRoundNumber.value || 1)) ?? null,
  );

  const statusBadge = computed(() => {
    switch (live.status.value) {
      case RoomStatus.Lobby:
        return { text: 'Lobby', cls: 'text-bg-info text-dark' };
      case RoomStatus.Buffering:
        return { text: 'Buffering Audio', cls: 'text-bg-secondary' };
      case RoomStatus.Playing:
        return { text: 'Playing', cls: 'text-bg-success' };
      case RoomStatus.Paused:
        return { text: 'Paused', cls: 'text-bg-warning text-dark' };
      case RoomStatus.SongSummary:
        return { text: 'Song Summary', cls: 'text-bg-primary' };
      case RoomStatus.RoundSummary:
        return { text: 'Round Summary', cls: 'text-bg-primary' };
      case RoomStatus.Finished:
        return { text: 'Finished', cls: 'text-bg-warning text-dark' };
      default:
        return { text: 'Unknown', cls: 'text-bg-secondary' };
    }
  });

  const sessionContext: HostSessionContext = {
    hub: gameHubClient,
    roomCode: readonly(live.roomCode),
    hostToken: readonly(hostToken),
    displayToken: readonly(stageLink.displayToken),
    requireHostToken,
    live: {
      status: readonly(live.status),
      gameRoundNumber: readonly(live.gameRoundNumber),
      roundNumber: readonly(live.roundNumber),
      totalRounds: readonly(live.totalRounds),
      songNumber: readonly(live.songNumber),
      effectiveSongsInRound: readonly(live.effectiveSongsInRound),
      hasMoreSongsInRound: live.hasMoreSongsInRound,
      isFinalRound: live.isFinalRound,
      isSummaryStage: live.isSummaryStage,
      scoringMode: readonly(live.scoringMode),
      currentRoundId: readonly(live.currentRoundId),
      currentTitleMask: readonly(live.currentTitleMask),
      currentArtistMask: readonly(live.currentArtistMask),
      timeRemainingMs: live.timeRemainingMs,
      progressPercent: live.progressPercent,
      activePlayerCount: readonly(live.activePlayerCount),
      topPlayers: readonly(live.topPlayers),
    },
    audio: {
      playbackProvider: readonly(audio.playbackProvider),
      audioStatus: readonly(audio.audioStatus),
      canSelectSpeaker: audio.canSelectSpeaker,
      outputDevices: readonly(audio.outputDevices),
      selectedOutputDeviceId: readonly(audio.selectedOutputDeviceId),
      setSpeakerDevice: audio.setSpeakerDevice,
      refreshOutputDevices: audio.refreshOutputDevices,
      unlockFromGesture: audio.unlockFromGesture,
      resumePlayback: audio.resumePlayback,
      syncFromPauseEvent: audio.syncFromPauseEvent,
      fadeOutForNextStep: audio.fadeOutForNextStep,
      setAudioErrorMessage: (msg) => {
        audio.audioErrorMessage.value = msg;
      },
      startUiTimer,
    },
    options: {
      roomOptions: readonly(roomOptions.roomOptions),
      endSongEarlyEnabled: readonly(roomOptions.endSongEarlyEnabled),
      autoAdvanceEnabled: readonly(roomOptions.autoAdvanceEnabled),
      summaryDelaySeconds: readonly(roomOptions.summaryDelaySeconds),
      scoreboardRevealIntervalMs: readonly(roomOptions.scoreboardRevealIntervalMs),
      updateRoomOptions: roomOptions.handleUpdateRoomOptions,
    },
    summary: {
      hostActiveSong: readonly(summary.hostActiveSong),
      hostUpNextSong: readonly(summary.hostUpNextSong),
      liveSolveFeed: readonly(summary.liveSolveFeed),
      scoreboardRevealed: readonly(summary.scoreboardRevealed),
      showJoinQrOverlay: readonly(summary.showJoinQrOverlay),
      displayConnectionCount: readonly(summary.displayConnectionCount),
      summaryRemainingMs: summary.summaryRemainingMs,
      applyScoreboardRevealedLocally: summary.applyScoreboardRevealedLocally,
      stopSummaryTimer: summary.stopSummaryTimer,
      revealScoreboard: summary.handleRevealScoreboard,
      toggleJoinQrOverlay: summary.handleToggleJoinQrOverlay,
    },
    scoreboards: {
      roundSummary: readonly(scoreboards.roundSummary),
      primaryBoardTitle: scoreboards.primaryBoardTitle,
      secondaryBoardTitle: scoreboards.secondaryBoardTitle,
      primaryBoardPlayers: scoreboards.primaryBoardPlayers,
      secondaryBoardPlayers: scoreboards.secondaryBoardPlayers,
    },
    lobby: {
      lobbyPlayersPage: readonly(lobby.lobbyPlayersPage),
      lobbyPage: readonly(lobby.lobbyPage),
      lobbyTotalPages: readonly(lobby.lobbyTotalPages),
      loadLobbyPlayersPage: lobby.loadLobbyPlayersPage,
    },
    stage: {
      stageUrl: stageLink.stageUrl,
      joinUrl: stageLink.joinUrl,
      copiedStageLink: readonly(stageLink.copiedStageLink),
      copiedJoinLink: readonly(stageLink.copiedJoinLink),
      openStageDisplay: stageLink.openStageDisplay,
      copyStageLink: stageLink.copyStageLink,
      copyJoinLink: stageLink.copyJoinLink,
      regenerateDisplayLink: stageLink.handleRegenerateDisplayLink,
    },
    ui: {
      busyAction: readonly(busyAction),
      errorMessage: readonly(errorMessage),
      setBusyAction: (busy) => {
        busyAction.value = busy;
      },
      setErrorMessage: (msg) => {
        errorMessage.value = msg;
      },
      playAgain: lifecycle.handlePlayAgain,
    },
  };

  onScopeDispose(() => {
    stopAllTimers();
    for (const unsubscribe of unsubscribers) {
      unsubscribe();
    }
    unsubscribers.length = 0;
  });

  return {
    sessionContext: sessionContext as HostSessionContext,
    roomCode: live.roomCode,
    displayToken: stageLink.displayToken,
    stageUrl: stageLink.stageUrl,
    status: live.status,
    roundNumber: live.roundNumber,
    totalRounds: live.totalRounds,
    gameRoundNumber: live.gameRoundNumber,
    songsPerRound: live.songsPerRound,
    songNumber: live.songNumber,
    effectiveSongsInRound: live.effectiveSongsInRound,
    roundPlaylistName: live.roundPlaylistName,
    scoringMode: live.scoringMode,
    currentTitleMask: live.currentTitleMask,
    currentArtistMask: live.currentArtistMask,
    hostActiveSong: summary.hostActiveSong,
    hostUpNextSong: summary.hostUpNextSong,
    liveSolveFeed: summary.liveSolveFeed,
    activePlayerCount: live.activePlayerCount,
    topPlayers: live.topPlayers,
    finalStandings: live.finalStandings,
    scoreboardRevealed: summary.scoreboardRevealed,
    showJoinQrOverlay: summary.showJoinQrOverlay,
    displayConnectionCount: summary.displayConnectionCount,
    roomOptions: roomOptions.roomOptions,
    autoAdvanceEnabled: roomOptions.autoAdvanceEnabled,
    summaryDelaySeconds: roomOptions.summaryDelaySeconds,
    endSongEarlyEnabled: roomOptions.endSongEarlyEnabled,
    scoreboardRevealIntervalMs: roomOptions.scoreboardRevealIntervalMs,
    roundPlans,
    currentRoundPlan,
    statusBadge,
    busyAction,
    reconnecting: live.reconnecting,
    errorMessage,
    copiedJoinLink: stageLink.copiedJoinLink,
    ...audio,
    ...lobby,
    ...scoreboards,
    ...transport,
    registerHubListeners,
    activeHostConflict: lifecycle.activeHostConflict,
    checkActiveHostRoom: lifecycle.checkActiveHostRoom,
    clearActiveHostConflict: lifecycle.clearActiveHostConflict,
    openConflictRoom: lifecycle.openConflictRoom,
    replaceConflictRoomAndCreate: lifecycle.replaceConflictRoomAndCreate,
    createGameRoom: lifecycle.createGameRoom,
    rejoinOrRecoverRoom: lifecycle.rejoinOrRecoverRoom,
    handleAutoAdvanceChange: roomOptions.handleAutoAdvanceChange,
    handleUpdateRoomOptions: roomOptions.handleUpdateRoomOptions,
    matchSettings,
    teams,
    handleUpdateMatchSettings,
    roundTheme: live.roundTheme,
    themeGuesses,
    themeBusy,
    handleUpdateRoundThemeConfig: async (gameRoundNumber: number, config: RoundThemeConfigDto) => {
      if (!live.roomCode.value || !hostToken.value) return;
      themeBusy.value = true;
      try {
        await gameHubClient.options.updateRoundThemeConfig(
          live.roomCode.value,
          hostToken.value,
          gameRoundNumber,
          config,
        );
      } catch (err) {
        errorMessage.value = err instanceof Error ? err.message : 'Unable to update theme settings.';
      } finally {
        themeBusy.value = false;
      }
    },
    handleUpdateRoundSongDuration: async (
      gameRoundNumber: number,
      songDurationSecondsOverride: number | null,
    ) => {
      if (!live.roomCode.value || !hostToken.value) return;
      themeBusy.value = true;
      try {
        await gameHubClient.options.updateRoundSongDuration(
          live.roomCode.value,
          hostToken.value,
          gameRoundNumber,
          songDurationSecondsOverride,
        );
      } catch (err) {
        errorMessage.value =
          err instanceof Error ? err.message : 'Unable to update round song duration.';
      } finally {
        themeBusy.value = false;
      }
    },
    handleSelectThemeWinner: async (guessId: string) => {
      if (!live.roomCode.value || !hostToken.value) return;
      themeBusy.value = true;
      try {
        await gameHubClient.options.selectThemeWinner(
          live.roomCode.value,
          hostToken.value,
          guessId,
        );
      } catch (err) {
        errorMessage.value = err instanceof Error ? err.message : 'Unable to select theme winner.';
      } finally {
        themeBusy.value = false;
      }
    },
    handleUnselectThemeWinner: async (guessId: string) => {
      if (!live.roomCode.value || !hostToken.value) return;
      themeBusy.value = true;
      try {
        await gameHubClient.options.unselectThemeWinner(
          live.roomCode.value,
          hostToken.value,
          guessId,
        );
      } catch (err) {
        errorMessage.value = err instanceof Error ? err.message : 'Unable to undo theme winner.';
      } finally {
        themeBusy.value = false;
      }
    },
    handleRevealScoreboard: summary.handleRevealScoreboard,
    openStageDisplay: stageLink.openStageDisplay,
    copyStageLink: stageLink.copyStageLink,
    handleRegenerateDisplayLink: stageLink.handleRegenerateDisplayLink,
    copyJoinLink: stageLink.copyJoinLink,
    handlePlayAgain: lifecycle.handlePlayAgain,
    maybeRecoverRouteRoom: lifecycle.maybeRecoverRouteRoom,
  };
}
