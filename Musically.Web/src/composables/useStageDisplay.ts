import { computed, onScopeDispose, shallowRef } from 'vue';
import type { RouteLocationNormalizedLoaded } from 'vue-router';
import { useRoundElapsedTimer } from '@/composables/useGameTimers';
import { useRoomLiveState } from '@/composables/useRoomLiveState';
import { useScoreboards } from '@/composables/useScoreboards';
import { gameHubClient } from '@/services/gameHubClient';
import {
  CompetitionFormat,
  type PlayerSummaryDto,
  type RaffleDrawPublicDto,
  RoomStatus,
  type RoomSyncSnapshotDto,
  type RoomTeamDto,
  type SummaryDetailsDto,
} from '@/types/game';
import { clampRevealIntervalMs, DEFAULT_REVEAL_INTERVAL_MS } from '@/utils/scoreboardReveal';
import { normalizeRoomCode } from '@/utils/sessionStorage';

export const STAGE_LOBBY_PAGE_SIZE = 12;
const STAGE_LOBBY_AUTO_SCROLL_MS = 5000;

/**
 * Strictly read-only, silent SignalR state coordinator for the TV/projector Stage Display (`/stage/:roomCode?dt=<token>`).
 * Drives Lobby QR/roster, Active Play masks/timer, and Summary/Finished dual scoreboards purely from server events.
 */
export function useStageDisplay(route: RouteLocationNormalizedLoaded) {
  const displayToken = shallowRef<string | null>(null);
  const connected = shallowRef(false);
  const connecting = shallowRef(false);
  const revoked = shallowRef(false);
  const errorMessage = shallowRef<string | null>(null);

  const scoreboardRevealed = shallowRef(false);
  const revealedStepIndex = shallowRef(0);
  const totalRevealSteps = shallowRef(0);
  const showJoinQrOverlay = shallowRef(false);
  const activeRaffleDraw = shallowRef<RaffleDrawPublicDto | null>(null);
  const eventTitle = shallowRef<string | null>(null);
  const leagueName = shallowRef<string | null>(null);
  const countsTowardStandings = shallowRef<boolean>(true);
  const teams = shallowRef<RoomTeamDto[]>([]);
  const teamsMode = shallowRef(false);
  const showTeamMembersOnStage = shallowRef(true);
  const scoreboardRevealIntervalMs = shallowRef(DEFAULT_REVEAL_INTERVAL_MS);
  const lobbyPlayersPage = shallowRef<PlayerSummaryDto[]>([]);
  const lobbyPage = shallowRef(1);
  const lobbyTotalPages = shallowRef(1);

  let lobbyRequestSeq = 0;
  let lobbyScrollTimerId: ReturnType<typeof setInterval> | null = null;
  const unsubscribers: Array<() => void> = [];

  const live = useRoomLiveState();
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

  const joinUrl = computed(() => {
    if (!live.roomCode.value) {
      return '';
    }
    const origin = typeof window !== 'undefined' ? window.location.origin : '';
    return `${origin}/play/${live.roomCode.value}`;
  });

  function stopLobbyAutoScroll(): void {
    if (lobbyScrollTimerId !== null) {
      clearInterval(lobbyScrollTimerId);
      lobbyScrollTimerId = null;
    }
  }

  function syncLobbyAutoScroll(): void {
    stopLobbyAutoScroll();
    if (live.status.value !== RoomStatus.Lobby || lobbyTotalPages.value <= 1 || revoked.value) {
      return;
    }
    lobbyScrollTimerId = setInterval(() => {
      if (live.status.value !== RoomStatus.Lobby || lobbyTotalPages.value <= 1 || revoked.value) {
        stopLobbyAutoScroll();
        return;
      }
      const nextPage = lobbyPage.value >= lobbyTotalPages.value ? 1 : lobbyPage.value + 1;
      void loadLobbyPlayersPage(nextPage);
    }, STAGE_LOBBY_AUTO_SCROLL_MS);
  }

  async function loadLobbyPlayersPage(requestedPage = lobbyPage.value): Promise<void> {
    if (
      !live.roomCode.value ||
      !displayToken.value ||
      live.status.value !== RoomStatus.Lobby ||
      revoked.value
    ) {
      return;
    }

    const targetPage = Math.max(1, requestedPage);
    lobbyPage.value = targetPage;
    const seq = ++lobbyRequestSeq;

    try {
      const pageResult = await gameHubClient.player.getDisplayPlayersPage(
        live.roomCode.value,
        displayToken.value,
        targetPage,
        STAGE_LOBBY_PAGE_SIZE,
      );
      if (
        seq !== lobbyRequestSeq ||
        live.status.value !== RoomStatus.Lobby ||
        !live.roomCode.value ||
        revoked.value
      ) {
        return;
      }

      lobbyPlayersPage.value = pageResult.players;
      lobbyPage.value = pageResult.page;
      lobbyTotalPages.value = pageResult.totalPages;
      live.activePlayerCount.value = pageResult.totalCount;
      syncLobbyAutoScroll();
    } catch {
      // Retain existing roster view during transient reconnects.
    }
  }

  function applySnapshot(snapshot: RoomSyncSnapshotDto): void {
    connected.value = true;
    revoked.value = false;
    errorMessage.value = null;
    live.applyCommonSnapshot(snapshot, scoreboards);
    live.activePlayerCount.value = Math.max(
      live.activePlayerCount.value,
      snapshot.topPlayers.length,
    );
    scoreboardRevealed.value = Boolean(snapshot.scoreboardRevealCompleted);
    revealedStepIndex.value = snapshot.revealedStepIndex ?? (scoreboardRevealed.value ? (snapshot.totalRevealSteps ?? 0) : 0);
    totalRevealSteps.value = snapshot.totalRevealSteps ?? 0;
    showJoinQrOverlay.value = Boolean(snapshot.showJoinQrOverlay);
    activeRaffleDraw.value = snapshot.activeRaffleDraw ?? null;
    eventTitle.value = snapshot.matchSettings?.eventTitle ?? null;
    leagueName.value = snapshot.leagueName ?? null;
    countsTowardStandings.value = snapshot.countsTowardStandings ?? true;
    teamsMode.value = snapshot.matchSettings?.competitionFormat === CompetitionFormat.Teams;
    showTeamMembersOnStage.value = snapshot.matchSettings?.showTeamMembersOnStage ?? true;
    teams.value = snapshot.teams ? [...snapshot.teams] : [];
    if (snapshot.roomOptions) {
      scoreboardRevealIntervalMs.value = clampRevealIntervalMs(
        snapshot.roomOptions.scoreboardRevealIntervalMs,
      );
    }

    if (snapshot.status === RoomStatus.Lobby) {
      stopUiTimer();
      void loadLobbyPlayersPage(1);
    } else if (snapshot.status === RoomStatus.Playing) {
      stopLobbyAutoScroll();
      startUiTimer();
    } else {
      stopLobbyAutoScroll();
      stopUiTimer();
      if (live.isSummaryStage.value || snapshot.status === RoomStatus.Finished) {
        void scoreboards.fetchFullScoreboards();
      }
    }
  }

  async function connectFromRoute(): Promise<void> {
    const rawCode = typeof route.params.roomCode === 'string' ? route.params.roomCode : '';
    const normalizedCode = normalizeRoomCode(rawCode);
    const rawToken = typeof route.query.dt === 'string' ? route.query.dt.trim() : '';

    if (!normalizedCode || !rawToken) {
      connected.value = false;
      revoked.value = false;
      errorMessage.value =
        'Stage Display requires a valid room code and display token link from the Host Admin Console.';
      return;
    }

    live.roomCode.value = normalizedCode;
    displayToken.value = rawToken;
    connecting.value = true;
    revoked.value = false;
    errorMessage.value = null;

    try {
      await gameHubClient.player.joinRoomAsDisplay(normalizedCode, rawToken);
    } catch (err) {
      connected.value = false;
      errorMessage.value =
        err instanceof Error ? err.message : 'Unable to connect to Stage Display.';
    } finally {
      connecting.value = false;
    }
  }

  function registerHubListeners(): void {
    unsubscribers.push(
      gameHubClient.setHandlers({
        FullStateSync: applySnapshot,
        RoomRosterUpdated: (count, players) => {
          live.activePlayerCount.value = count;
          live.topPlayers.value = players;
          if (live.status.value === RoomStatus.Lobby) {
            void loadLobbyPlayersPage(lobbyPage.value);
          }
        },
        RoundStarted: (
          roundId,
          roundNum,
          total,
          initialTitleMask,
          initialArtistMask,
          roundDurationMs,
        ) => {
          stopLobbyAutoScroll();
          scoreboardRevealed.value = false;
          revealedStepIndex.value = 0;
          totalRevealSteps.value = 0;
          showJoinQrOverlay.value = false;
          live.applyRoundStarted(
            roundId,
            roundNum,
            total,
            initialTitleMask,
            initialArtistMask,
            roundDurationMs,
            scoreboards,
          );
          startUiTimer();
        },
        SongContextUpdated: live.applySongContextUpdated,
        RevealCharacters: live.applyRevealCharacters,
        RaffleDrawUpdated: (draw) => {
          activeRaffleDraw.value = draw;
        },
        RoundThemeUpdated: live.applyRoundThemeUpdated,
        MatchSettingsUpdated: (settings) => {
          eventTitle.value = settings.eventTitle ?? null;
          teamsMode.value = settings.competitionFormat === CompetitionFormat.Teams;
          showTeamMembersOnStage.value = settings.showTeamMembersOnStage ?? true;
        },
        RoomTeamsUpdated: (nextTeams) => {
          teams.value = [...nextTeams];
        },
        RoundPaused: (roundId, pausedElapsedMs) => {
          if (live.applyRoundPaused(roundId, pausedElapsedMs)) {
            stopUiTimer();
          }
        },
        RoundResumed: (roundId, resumedElapsedMs) => {
          if (live.applyRoundResumed(roundId, resumedElapsedMs)) {
            startUiTimer();
          }
        },
        StageSummaryUpdated: (summary: SummaryDetailsDto) => {
          stopLobbyAutoScroll();
          stopUiTimer();
          const isNewSummary =
            live.status.value !== summary.status ||
            live.gameRoundNumber.value !== summary.gameRoundNumber ||
            live.songNumber.value !== summary.songNumber;
          if (isNewSummary) {
            scoreboardRevealed.value = false;
            revealedStepIndex.value = 1;
            showJoinQrOverlay.value = false;
          }
          live.applyStageSummaryUpdated(summary, scoreboards);
          void scoreboards.fetchFullScoreboards();
        },
        StandingsUpdated: (summary, updatedTopPlayers) => {
          live.topPlayers.value = updatedTopPlayers;
          if (summary) {
            scoreboards.applySummaryDetails(summary);
            if (summary.status === RoomStatus.Finished) {
              live.finalStandings.value = summary.secondaryTop;
            }
          }
          if (live.isSummaryStage.value || live.status.value === RoomStatus.Finished) {
            void scoreboards.fetchFullScoreboards();
          }
        },
        ScoreboardStepUpdated: (stepIndex, totalSteps) => {
          revealedStepIndex.value = stepIndex;
          totalRevealSteps.value = totalSteps;
          if (totalSteps === 0 || stepIndex >= totalSteps) {
            scoreboardRevealed.value = true;
          }
        },
        ScoreboardRevealCompleted: () => {
          scoreboardRevealed.value = true;
          if (totalRevealSteps.value > 0) {
            revealedStepIndex.value = totalRevealSteps.value;
          }
        },
        StageJoinQrOverlayUpdated: (visible) => {
          showJoinQrOverlay.value = visible;
        },
        RoomOptionsUpdated: (options) => {
          live.applyRoomOptions(options);
          scoreboardRevealIntervalMs.value = clampRevealIntervalMs(
            options.scoreboardRevealIntervalMs,
          );
        },
        GameEnded: (totalRoundsCount, finalLeaderboard) => {
          stopLobbyAutoScroll();
          stopUiTimer();
          if (live.status.value !== RoomStatus.Finished) {
            scoreboardRevealed.value = false;
            revealedStepIndex.value = 1;
            showJoinQrOverlay.value = false;
          }
          live.applyGameEnded(totalRoundsCount, finalLeaderboard);
          void scoreboards.fetchFullScoreboards();
        },
        DisplayTokenRevoked: (revokedRoomCode) => {
          if (!live.roomCode.value || revokedRoomCode === live.roomCode.value) {
            stopLobbyAutoScroll();
            stopUiTimer();
            connected.value = false;
            revoked.value = true;
            errorMessage.value =
              'This Stage Display link was rotated by the host. Open the updated Stage link from the Host Admin Console.';
          }
        },
      }),
    );

    unsubscribers.push(
      gameHubClient.onReconnecting(() => {
        if (!revoked.value) {
          live.reconnecting.value = true;
        }
      }),
      gameHubClient.onClose(() => {
        live.reconnecting.value = false;
      }),
      gameHubClient.onReconnected(async () => {
        live.reconnecting.value = false;
        if (!revoked.value && live.roomCode.value && displayToken.value) {
          await connectFromRoute();
        }
      }),
    );
  }

  onScopeDispose(() => {
    stopLobbyAutoScroll();
    stopUiTimer();
    for (const unsubscribe of unsubscribers) {
      unsubscribe();
    }
    unsubscribers.length = 0;
  });

  return {
    roomCode: live.roomCode,
    connected,
    connecting,
    reconnecting: live.reconnecting,
    revoked,
    errorMessage,
    status: live.status,
    roundNumber: live.roundNumber,
    totalRounds: live.totalRounds,
    gameRoundNumber: live.gameRoundNumber,
    songsPerRound: live.songsPerRound,
    songNumber: live.songNumber,
    effectiveSongsInRound: live.effectiveSongsInRound,
    roundPlaylistName: live.roundPlaylistName,
    scoringMode: live.scoringMode,
    currentRoundId: live.currentRoundId,
    currentTitleMask: live.currentTitleMask,
    currentArtistMask: live.currentArtistMask,
    elapsedMs: live.elapsedMs,
    durationMs: live.durationMs,
    activePlayerCount: live.activePlayerCount,
    topPlayers: live.topPlayers,
    finalStandings: live.finalStandings,
    scoreboardRevealed,
    revealedStepIndex,
    totalRevealSteps,
    showJoinQrOverlay,
    activeRaffleDraw,
    roundTheme: live.roundTheme,
    eventTitle,
    leagueName,
    countsTowardStandings,
    teams,
    teamsMode,
    showTeamMembersOnStage,
    scoreboardRevealIntervalMs,
    hideLiveScoresUntilSummary: live.hideLiveScoresUntilSummary,
    showStageSolvers: live.showStageSolvers,
    lobbyPlayersPage,
    lobbyPage,
    lobbyTotalPages,
    joinUrl,
    timeRemainingMs: live.timeRemainingMs,
    progressPercent: live.progressPercent,
    ...scoreboards,
    loadLobbyPlayersPage,
    registerHubListeners,
    connectFromRoute,
  };
}
