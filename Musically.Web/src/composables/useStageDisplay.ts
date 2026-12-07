import { computed, onScopeDispose, ref, shallowRef } from 'vue';
import type { RouteLocationNormalizedLoaded } from 'vue-router';
import { useRoundElapsedTimer } from '@/composables/useGameTimers';
import { useScoreboards } from '@/composables/useScoreboards';
import { gameHubClient } from '@/services/gameHubClient';
import {
  type PlayerSummaryDto,
  RoomStatus,
  type RoomSyncSnapshotDto,
  ScoringMode,
  type SongContextDto,
  type SummaryDetailsDto,
} from '@/types/game';
import {
  applyRevealsToDualMasks,
  DEFAULT_GAME_ROUNDS,
  DEFAULT_ROUND_DURATION_MS,
  DEFAULT_SONGS_PER_ROUND,
} from '@/utils/maskUtils';
import { clampRevealIntervalMs, DEFAULT_REVEAL_INTERVAL_MS } from '@/utils/scoreboardReveal';
import { normalizeRoomCode } from '@/utils/sessionStorage';

export const STAGE_LOBBY_PAGE_SIZE = 12;
const STAGE_LOBBY_AUTO_SCROLL_MS = 5000;

/**
 * Strictly read-only, silent SignalR state coordinator for the TV/projector Stage Display (`/stage/:roomCode?dt=<token>`).
 * Drives Lobby QR/roster, Active Play masks/timer, and Summary/Finished dual scoreboards purely from server events.
 */
export function useStageDisplay(route: RouteLocationNormalizedLoaded) {
  const roomCode = shallowRef<string | null>(null);
  const displayToken = shallowRef<string | null>(null);
  const connected = shallowRef(false);
  const connecting = shallowRef(false);
  const reconnecting = shallowRef(false);
  const revoked = shallowRef(false);
  const errorMessage = shallowRef<string | null>(null);

  const status = ref<RoomStatus>(RoomStatus.Lobby);
  const roundNumber = ref(0);
  const totalRounds = ref(DEFAULT_GAME_ROUNDS);
  const gameRoundNumber = ref(0);
  const songsPerRound = ref(DEFAULT_SONGS_PER_ROUND);
  const songNumber = ref(0);
  const effectiveSongsInRound = ref(DEFAULT_SONGS_PER_ROUND);
  const roundPlaylistName = ref<string | null>(null);
  const scoringMode = ref<ScoringMode>(ScoringMode.Absolute);
  const currentRoundId = ref<string | null>(null);
  const currentTitleMask = ref('');
  const currentArtistMask = ref('');
  const elapsedMs = ref(0);
  const durationMs = ref(DEFAULT_ROUND_DURATION_MS);
  const activePlayerCount = ref(0);
  const topPlayers = ref<PlayerSummaryDto[]>([]);
  const finalStandings = ref<PlayerSummaryDto[]>([]);
  const scoreboardRevealed = ref(false);
  const scoreboardRevealIntervalMs = ref(DEFAULT_REVEAL_INTERVAL_MS);

  const lobbyPlayersPage = ref<PlayerSummaryDto[]>([]);
  const lobbyPage = shallowRef(1);
  const lobbyTotalPages = shallowRef(1);

  let lobbyRequestSeq = 0;
  let lobbyScrollTimerId: ReturnType<typeof setInterval> | null = null;
  const unsubscribers: Array<() => void> = [];

  const scoreboards = useScoreboards({
    roomCode,
    status,
    gameRoundNumber,
    roundNumber,
    songNumber,
    topPlayers,
    finalStandings,
  });

  const { startUiTimer, stopUiTimer } = useRoundElapsedTimer(status, elapsedMs, durationMs);

  const joinUrl = computed(() => {
    if (!roomCode.value) {
      return '';
    }
    const origin = typeof window !== 'undefined' ? window.location.origin : '';
    return `${origin}/play/${roomCode.value}`;
  });

  const timeRemainingMs = computed(() => Math.max(0, durationMs.value - elapsedMs.value));
  const progressPercent = computed(() => {
    if (durationMs.value <= 0) {
      return 0;
    }
    return Math.min(100, Math.max(0, Math.round((elapsedMs.value / durationMs.value) * 100)));
  });

  function stopLobbyAutoScroll(): void {
    if (lobbyScrollTimerId !== null) {
      clearInterval(lobbyScrollTimerId);
      lobbyScrollTimerId = null;
    }
  }

  function syncLobbyAutoScroll(): void {
    stopLobbyAutoScroll();
    if (status.value !== RoomStatus.Lobby || lobbyTotalPages.value <= 1 || revoked.value) {
      return;
    }
    lobbyScrollTimerId = setInterval(() => {
      if (status.value !== RoomStatus.Lobby || lobbyTotalPages.value <= 1 || revoked.value) {
        stopLobbyAutoScroll();
        return;
      }
      const nextPage = lobbyPage.value >= lobbyTotalPages.value ? 1 : lobbyPage.value + 1;
      void loadLobbyPlayersPage(nextPage);
    }, STAGE_LOBBY_AUTO_SCROLL_MS);
  }

  async function loadLobbyPlayersPage(requestedPage = lobbyPage.value): Promise<void> {
    if (
      !roomCode.value ||
      !displayToken.value ||
      status.value !== RoomStatus.Lobby ||
      revoked.value
    ) {
      return;
    }

    const targetPage = Math.max(1, requestedPage);
    lobbyPage.value = targetPage;
    const seq = ++lobbyRequestSeq;

    try {
      const pageResult = await gameHubClient.getDisplayPlayersPage(
        roomCode.value,
        displayToken.value,
        targetPage,
        STAGE_LOBBY_PAGE_SIZE,
      );
      if (
        seq !== lobbyRequestSeq ||
        status.value !== RoomStatus.Lobby ||
        !roomCode.value ||
        revoked.value
      ) {
        return;
      }

      lobbyPlayersPage.value = pageResult.players;
      lobbyPage.value = pageResult.page;
      lobbyTotalPages.value = pageResult.totalPages;
      activePlayerCount.value = pageResult.totalCount;
      syncLobbyAutoScroll();
    } catch {
      // Retain existing roster view during transient reconnects.
    }
  }

  function applySnapshot(snapshot: RoomSyncSnapshotDto): void {
    roomCode.value = snapshot.roomCode;
    connected.value = true;
    revoked.value = false;
    errorMessage.value = null;
    status.value = snapshot.status;
    roundNumber.value = snapshot.roundNumber;
    totalRounds.value = snapshot.totalRounds;
    gameRoundNumber.value = snapshot.gameRoundNumber ?? (snapshot.roundNumber || 0);
    songsPerRound.value = snapshot.songsPerRound ?? DEFAULT_SONGS_PER_ROUND;
    songNumber.value = snapshot.songNumber ?? (snapshot.roundNumber > 0 ? 1 : 0);
    effectiveSongsInRound.value = snapshot.effectiveSongsInRound ?? songsPerRound.value;
    roundPlaylistName.value = snapshot.roundPlaylistName ?? null;
    scoringMode.value = snapshot.scoringMode ?? ScoringMode.Absolute;
    currentRoundId.value = snapshot.currentRoundId;
    currentTitleMask.value = snapshot.currentTitleMask ?? snapshot.currentMask ?? '';
    currentArtistMask.value = snapshot.currentArtistMask ?? '';
    elapsedMs.value = snapshot.elapsedMs;
    durationMs.value = snapshot.durationMs || DEFAULT_ROUND_DURATION_MS;
    topPlayers.value = snapshot.topPlayers;
    activePlayerCount.value = Math.max(activePlayerCount.value, snapshot.topPlayers.length);
    scoreboardRevealed.value = Boolean(snapshot.scoreboardRevealCompleted);
    if (snapshot.roomOptions) {
      scoreboardRevealIntervalMs.value = clampRevealIntervalMs(
        snapshot.roomOptions.scoreboardRevealIntervalMs,
      );
    }
    scoreboards.applySummaryDetails(snapshot.summaryDetails);

    if (snapshot.status === RoomStatus.Lobby) {
      stopUiTimer();
      void loadLobbyPlayersPage(1);
    } else if (snapshot.status === RoomStatus.Playing) {
      stopLobbyAutoScroll();
      startUiTimer();
    } else if (snapshot.status === RoomStatus.Paused || snapshot.status === RoomStatus.Buffering) {
      stopLobbyAutoScroll();
      stopUiTimer();
    } else if (
      snapshot.status === RoomStatus.SongSummary ||
      snapshot.status === RoomStatus.RoundSummary
    ) {
      stopLobbyAutoScroll();
      stopUiTimer();
      void scoreboards.fetchFullScoreboards();
    } else if (snapshot.status === RoomStatus.Finished) {
      stopLobbyAutoScroll();
      stopUiTimer();
      finalStandings.value = snapshot.topPlayers;
      void scoreboards.fetchFullScoreboards();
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

    roomCode.value = normalizedCode;
    displayToken.value = rawToken;
    connecting.value = true;
    revoked.value = false;
    errorMessage.value = null;

    try {
      await gameHubClient.joinRoomAsDisplay(normalizedCode, rawToken);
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
        FullStateSync: (snapshot) => {
          applySnapshot(snapshot);
        },
        RoomRosterUpdated: (count, players) => {
          activePlayerCount.value = count;
          topPlayers.value = players;
          if (status.value === RoomStatus.Lobby) {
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
          status.value = RoomStatus.Playing;
          scoreboardRevealed.value = false;
          currentRoundId.value = roundId;
          roundNumber.value = roundNum;
          totalRounds.value = total;
          currentTitleMask.value = initialTitleMask;
          currentArtistMask.value = initialArtistMask;
          elapsedMs.value = 0;
          durationMs.value = roundDurationMs || DEFAULT_ROUND_DURATION_MS;
          scoreboards.clearScoreboards();
          startUiTimer();
        },
        SongContextUpdated: (context: SongContextDto) => {
          gameRoundNumber.value = context.gameRoundNumber;
          totalRounds.value = context.totalGameRounds;
          songNumber.value = context.songNumber;
          effectiveSongsInRound.value = context.effectiveSongsInRound;
          roundPlaylistName.value = context.roundPlaylistName;
          scoringMode.value = context.scoringMode;
        },
        RevealCharacters: (roundId, reveals) => {
          if (roundId === currentRoundId.value) {
            const updated = applyRevealsToDualMasks(
              currentTitleMask.value,
              currentArtistMask.value,
              reveals,
            );
            currentTitleMask.value = updated.titleMask;
            currentArtistMask.value = updated.artistMask;
          }
        },
        RoundPaused: (roundId, pausedElapsedMs) => {
          if (!currentRoundId.value || roundId === currentRoundId.value) {
            status.value = RoomStatus.Paused;
            elapsedMs.value = pausedElapsedMs;
            stopUiTimer();
          }
        },
        RoundResumed: (roundId, resumedElapsedMs) => {
          if (!currentRoundId.value || roundId === currentRoundId.value) {
            status.value = RoomStatus.Playing;
            elapsedMs.value = resumedElapsedMs;
            startUiTimer();
          }
        },
        RoundEnded: (roundId, title, artist, albumArtUrl, leaderboard) => {
          stopUiTimer();
          if (status.value !== RoomStatus.Finished && status.value !== RoomStatus.SongSummary) {
            status.value = RoomStatus.RoundSummary;
            scoreboardRevealed.value = false;
          }
          scoreboards.roundSummary.value = { roundId, title, artist, albumArtUrl, leaderboard };
          topPlayers.value = leaderboard;
        },
        StageSummaryUpdated: (summary: SummaryDetailsDto) => {
          stopLobbyAutoScroll();
          stopUiTimer();
          const isNewSummary =
            status.value !== summary.status ||
            gameRoundNumber.value !== summary.gameRoundNumber ||
            songNumber.value !== summary.songNumber;
          if (isNewSummary) {
            scoreboardRevealed.value = false;
          }
          status.value = summary.status;
          gameRoundNumber.value = summary.gameRoundNumber;
          totalRounds.value = summary.totalGameRounds;
          songNumber.value = summary.songNumber;
          effectiveSongsInRound.value = summary.effectiveSongsInRound;
          roundPlaylistName.value = summary.roundPlaylistName;
          scoringMode.value = summary.scoringMode;
          scoreboards.applySummaryDetails(summary);
          topPlayers.value = summary.secondaryTop;
          if (summary.status === RoomStatus.Finished) {
            finalStandings.value = summary.secondaryTop;
          }
          void scoreboards.fetchFullScoreboards();
        },
        StandingsUpdated: (summary, updatedTopPlayers) => {
          topPlayers.value = updatedTopPlayers;
          if (summary) {
            scoreboards.applySummaryDetails(summary);
            if (summary.status === RoomStatus.Finished) {
              finalStandings.value = summary.secondaryTop;
            }
          }
          if (
            status.value === RoomStatus.SongSummary ||
            status.value === RoomStatus.RoundSummary ||
            status.value === RoomStatus.Finished
          ) {
            void scoreboards.fetchFullScoreboards();
          }
        },
        ScoreboardRevealCompleted: () => {
          scoreboardRevealed.value = true;
        },
        RoomOptionsUpdated: (options) => {
          scoreboardRevealIntervalMs.value = clampRevealIntervalMs(options.scoreboardRevealIntervalMs);
        },
        GameEnded: (totalRoundsCount, finalLeaderboard) => {
          stopLobbyAutoScroll();
          stopUiTimer();
          if (status.value !== RoomStatus.Finished) {
            scoreboardRevealed.value = false;
          }
          status.value = RoomStatus.Finished;
          totalRounds.value = totalRoundsCount;
          finalStandings.value = finalLeaderboard;
          topPlayers.value = finalLeaderboard;
          void scoreboards.fetchFullScoreboards();
        },
        DisplayTokenRevoked: (revokedRoomCode) => {
          if (!roomCode.value || revokedRoomCode === roomCode.value) {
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
          reconnecting.value = true;
        }
      }),
    );
    unsubscribers.push(
      gameHubClient.onClose(() => {
        reconnecting.value = false;
      }),
    );
    unsubscribers.push(
      gameHubClient.onReconnected(async () => {
        reconnecting.value = false;
        if (!revoked.value && roomCode.value && displayToken.value) {
          await connectFromRoute();
        }
      }),
    );
  }

  async function notifyRevealCompleted(): Promise<void> {
    if (
      !roomCode.value ||
      !displayToken.value ||
      scoreboardRevealed.value ||
      (status.value !== RoomStatus.SongSummary &&
        status.value !== RoomStatus.RoundSummary &&
        status.value !== RoomStatus.Finished)
    ) {
      return;
    }
    try {
      await gameHubClient.notifyStageRevealCompleted(roomCode.value, displayToken.value);
    } catch {
      // Ignore transient disconnect/race when advancing summary stages.
    }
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
    roomCode,
    connected,
    connecting,
    reconnecting,
    revoked,
    errorMessage,
    status,
    roundNumber,
    totalRounds,
    gameRoundNumber,
    songsPerRound,
    songNumber,
    effectiveSongsInRound,
    roundPlaylistName,
    scoringMode,
    currentRoundId,
    currentTitleMask,
    currentArtistMask,
    elapsedMs,
    durationMs,
    activePlayerCount,
    topPlayers,
    finalStandings,
    scoreboardRevealed,
    scoreboardRevealIntervalMs,
    lobbyPlayersPage,
    lobbyPage,
    lobbyTotalPages,
    joinUrl,
    timeRemainingMs,
    progressPercent,
    ...scoreboards,
    registerHubListeners,
    connectFromRoute,
    loadLobbyPlayersPage,
    notifyRevealCompleted,
  };
}
