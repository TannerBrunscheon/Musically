import { computed, onScopeDispose, ref } from 'vue';
import type { RouteLocationNormalizedLoaded, Router } from 'vue-router';
import { useRoundElapsedTimer } from '@/composables/useGameTimers';
import { PENDING_GUEST_CLAIM_KEY } from '@/composables/useGuestClaim';
import { useScoreboards } from '@/composables/useScoreboards';
import { gameHubClient } from '@/services/gameHubClient';
import {
  type PlayerSolveOutcome,
  type PlayerSummaryDto,
  RoomStatus,
  type RoomSyncSnapshotDto,
  ScoringMode,
  type SongContextDto,
  type SummaryDetailsDto,
} from '@/types/game';
import { applyRevealsToDualMasks, DEFAULT_ROUND_DURATION_MS } from '@/utils/maskUtils';
import { getOrCreatePlayerSessionId, normalizeRoomCode } from '@/utils/sessionStorage';

export const PLAYER_DISPLAY_NAME_KEY = 'musically.playerDisplayName';
const ACTIVE_PLAYER_ROOM_KEY = 'musically.activePlayerRoom';

export interface SavedActiveRoom {
  roomCode: string;
  displayName: string;
}

export function readSavedActiveRoom(): SavedActiveRoom | null {
  try {
    const raw = globalThis.sessionStorage?.getItem(ACTIVE_PLAYER_ROOM_KEY);
    if (!raw) {
      return null;
    }
    const parsed = JSON.parse(raw) as Partial<SavedActiveRoom>;
    if (parsed.roomCode && parsed.displayName) {
      return {
        roomCode: normalizeRoomCode(parsed.roomCode),
        displayName: parsed.displayName,
      };
    }
  } catch {
    // Ignore corrupt sessionStorage entries.
  }
  return null;
}

export function saveActiveRoom(code: string, name: string): void {
  try {
    globalThis.sessionStorage?.setItem(
      ACTIVE_PLAYER_ROOM_KEY,
      JSON.stringify({ roomCode: normalizeRoomCode(code), displayName: name }),
    );
  } catch {
    // Ignore storage quota errors.
  }
}

function clearSavedActiveRoom(): void {
  try {
    globalThis.sessionStorage?.removeItem(ACTIVE_PLAYER_ROOM_KEY);
  } catch {
    // Ignore storage errors.
  }
}

/**
 * Coordinates Player room membership, live SignalR sync, score/placement tracking,
 * and stage state transitions cleanly separated from join form, guess input, and stats claim UI.
 */
export function usePlayerGame(route: RouteLocationNormalizedLoaded, router: Router) {
  const playerSessionId = getOrCreatePlayerSessionId();

  const joining = ref(false);
  const joinError = ref<string | null>(null);
  const kickedMessage = ref<string | null>(null);
  const joinedRoomCode = ref<string | null>(null);
  const joinedDisplayName = ref('');

  const status = ref<RoomStatus>(RoomStatus.Lobby);
  const roundNumber = ref(0);
  const totalRounds = ref(10);
  const gameRoundNumber = ref(0);
  const songsPerRound = ref(1);
  const songNumber = ref(0);
  const effectiveSongsInRound = ref(1);
  const roundPlaylistName = ref<string | null>(null);
  const scoringMode = ref<ScoringMode>(ScoringMode.Absolute);
  const currentRoundId = ref<string | null>(null);
  const currentTitleMask = ref('');
  const currentArtistMask = ref('');
  const elapsedMs = ref(0);
  const durationMs = ref(DEFAULT_ROUND_DURATION_MS);

  const hasSolvedTitle = ref(false);
  const hasSolvedArtist = ref(false);
  const hasSolvedCurrentRound = computed(() => hasSolvedTitle.value && hasSolvedArtist.value);
  const callerTotalScore = ref(0);
  const callerRoundScore = ref(0);
  const callerSongScore = ref(0);
  const personalOutcome = ref<PlayerSolveOutcome | null>(null);
  const roundsSolvedCount = ref(0);
  const solvedRoundIds = new Set<string>();

  const topPlayers = ref<PlayerSummaryDto[]>([]);
  const finalStandings = ref<PlayerSummaryDto[]>([]);
  const reconnecting = ref(false);

  const unsubscribers: Array<() => void> = [];
  const { startUiTimer, stopUiTimer } = useRoundElapsedTimer(status, elapsedMs, durationMs);
  const scoreboards = useScoreboards({
    roomCode: joinedRoomCode,
    status,
    gameRoundNumber,
    roundNumber,
    songNumber,
    topPlayers,
    finalStandings,
  });

  const timeRemainingMs = computed(() => Math.max(0, durationMs.value - elapsedMs.value));
  const progressPercent = computed(() => {
    if (durationMs.value <= 0) {
      return 0;
    }
    return Math.min(100, Math.max(0, Math.round((elapsedMs.value / durationMs.value) * 100)));
  });

  function findPlayerRank(list: readonly PlayerSummaryDto[]): number | null {
    const target = joinedDisplayName.value.trim().toLowerCase();
    if (!target) {
      return null;
    }
    const idx = list.findIndex((p) => p.displayName.trim().toLowerCase() === target);
    return idx >= 0 ? idx + 1 : null;
  }

  const primaryPlacementRank = computed(() => findPlayerRank(scoreboards.primaryBoardPlayers.value));
  const secondaryPlacementRank = computed(() =>
    findPlayerRank(scoreboards.secondaryBoardPlayers.value),
  );
  const finalRank = computed(() => {
    const list =
      scoreboards.secondaryBoardPlayers.value.length > 0
        ? scoreboards.secondaryBoardPlayers.value
        : topPlayers.value;
    return findPlayerRank(list);
  });

  function applySnapshot(snapshot: RoomSyncSnapshotDto): void {
    joinedRoomCode.value = snapshot.roomCode;
    status.value = snapshot.status;
    roundNumber.value = snapshot.roundNumber;
    totalRounds.value = snapshot.totalRounds;
    gameRoundNumber.value = snapshot.gameRoundNumber ?? (snapshot.roundNumber || 0);
    songsPerRound.value = snapshot.songsPerRound ?? 1;
    songNumber.value = snapshot.songNumber ?? (snapshot.roundNumber > 0 ? 1 : 0);
    effectiveSongsInRound.value = snapshot.effectiveSongsInRound ?? songsPerRound.value;
    roundPlaylistName.value = snapshot.roundPlaylistName ?? null;
    scoringMode.value = snapshot.scoringMode ?? ScoringMode.Absolute;
    currentRoundId.value = snapshot.currentRoundId;
    currentTitleMask.value = snapshot.currentTitleMask ?? snapshot.currentMask ?? '';
    currentArtistMask.value = snapshot.currentArtistMask ?? '';
    elapsedMs.value = snapshot.elapsedMs;
    durationMs.value = snapshot.durationMs || DEFAULT_ROUND_DURATION_MS;
    hasSolvedTitle.value = snapshot.hasSolvedTitle ?? snapshot.hasSolvedCurrentRound;
    hasSolvedArtist.value = snapshot.hasSolvedArtist ?? snapshot.hasSolvedCurrentRound;
    callerTotalScore.value = snapshot.callerTotalScore;
    callerRoundScore.value = snapshot.callerRoundScore ?? snapshot.callerTotalScore;
    callerSongScore.value = snapshot.callerSongScore ?? 0;
    topPlayers.value = snapshot.topPlayers;
    scoreboards.applySummaryDetails(snapshot.summaryDetails);

    if ((hasSolvedTitle.value || hasSolvedArtist.value) && snapshot.currentRoundId) {
      solvedRoundIds.add(snapshot.currentRoundId);
      roundsSolvedCount.value = solvedRoundIds.size;
    }

    if (snapshot.status === RoomStatus.Playing) {
      startUiTimer();
    } else {
      stopUiTimer();
    }

    if (snapshot.status === RoomStatus.SongSummary || snapshot.status === RoomStatus.RoundSummary) {
      void scoreboards.fetchFullScoreboards();
    }
    if (snapshot.status === RoomStatus.Finished) {
      finalStandings.value = snapshot.topPlayers;
      void scoreboards.fetchFullScoreboards();
    }
  }

  async function joinRoom(code: string, name: string): Promise<void> {
    const normalizedCode = normalizeRoomCode(code);
    const trimmedName = name.trim();
    if (!normalizedCode) {
      joinError.value = 'Enter a room code.';
      return;
    }
    if (!trimmedName) {
      joinError.value = 'Enter a display name.';
      return;
    }

    joining.value = true;
    joinError.value = null;
    kickedMessage.value = null;

    try {
      await gameHubClient.joinRoomAsPlayer(normalizedCode, playerSessionId, trimmedName);
      joinedDisplayName.value = trimmedName;
      globalThis.localStorage?.setItem(PLAYER_DISPLAY_NAME_KEY, trimmedName);
      joinedRoomCode.value = normalizedCode;
      saveActiveRoom(normalizedCode, trimmedName);
      if (route.params.roomCode !== normalizedCode) {
        await router.replace({ name: 'play', params: { roomCode: normalizedCode } });
      }
    } catch (err) {
      clearSavedActiveRoom();
      joinedRoomCode.value = null;
      joinError.value = err instanceof Error ? err.message : 'Could not join room.';
    } finally {
      joining.value = false;
    }
  }

  function registerHubListeners(): void {
    unsubscribers.push(
      gameHubClient.setHandlers({
        FullStateSync: (snapshot) => {
          applySnapshot(snapshot);
        },
        RoundStarted: (
          roundId,
          roundNum,
          total,
          initialTitleMask,
          initialArtistMask,
          roundDurationMs,
        ) => {
          status.value = RoomStatus.Playing;
          currentRoundId.value = roundId;
          roundNumber.value = roundNum;
          totalRounds.value = total;
          currentTitleMask.value = initialTitleMask;
          currentArtistMask.value = initialArtistMask;
          elapsedMs.value = 0;
          durationMs.value = roundDurationMs || DEFAULT_ROUND_DURATION_MS;
          hasSolvedTitle.value = false;
          hasSolvedArtist.value = false;
          personalOutcome.value = null;
          scoreboards.clearScoreboards();
          callerSongScore.value = 0;
          startUiTimer();
        },
        SongContextUpdated: (context: SongContextDto) => {
          gameRoundNumber.value = context.gameRoundNumber;
          totalRounds.value = context.totalGameRounds;
          songNumber.value = context.songNumber;
          effectiveSongsInRound.value = context.effectiveSongsInRound;
          roundPlaylistName.value = context.roundPlaylistName;
          scoringMode.value = context.scoringMode;
          if (context.songNumber === 1) {
            callerRoundScore.value = callerSongScore.value;
          }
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
        GuessAccepted: (roundId, target, pointsAwarded, totalScore, rankInRound, fullySolved) => {
          if (currentRoundId.value && roundId !== currentRoundId.value) {
            return;
          }
          const normalizedTarget = target.toLowerCase();
          if (normalizedTarget === 'artist') {
            hasSolvedArtist.value = true;
          } else {
            hasSolvedTitle.value = true;
          }

          const prev = personalOutcome.value?.roundId === roundId ? personalOutcome.value : null;
          const titleSolve =
            normalizedTarget === 'title' ? { pointsAwarded, rankInRound } : (prev?.titleSolve ?? null);
          const artistSolve =
            normalizedTarget === 'artist' ? { pointsAwarded, rankInRound } : (prev?.artistSolve ?? null);

          callerTotalScore.value = totalScore;
          callerSongScore.value += pointsAwarded;
          callerRoundScore.value += pointsAwarded;
          personalOutcome.value = {
            roundId,
            titleSolve,
            artistSolve,
            pointsAwarded: (prev?.pointsAwarded ?? 0) + pointsAwarded,
            totalScore,
            rankInRound,
            fullySolved,
          };
          solvedRoundIds.add(roundId);
          roundsSolvedCount.value = solvedRoundIds.size;
        },
        RoundEnded: (roundId, title, artist, albumArtUrl, leaderboard) => {
          stopUiTimer();
          if (status.value !== RoomStatus.Finished && status.value !== RoomStatus.SongSummary) {
            status.value = RoomStatus.RoundSummary;
          }
          scoreboards.roundSummary.value = { roundId, title, artist, albumArtUrl, leaderboard };
          topPlayers.value = leaderboard;
        },
        StageSummaryUpdated: (summary: SummaryDetailsDto) => {
          stopUiTimer();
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
          const selfMatch = updatedTopPlayers.find(
            (p) =>
              p.displayName.trim().toLowerCase() === joinedDisplayName.value.trim().toLowerCase(),
          );
          if (selfMatch) {
            callerTotalScore.value = selfMatch.totalScore;
          }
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
        KickedFromRoom: (_kickedRoomCode, reason) => {
          stopUiTimer();
          clearSavedActiveRoom();
          joinedRoomCode.value = null;
          currentRoundId.value = null;
          currentTitleMask.value = '';
          currentArtistMask.value = '';
          scoreboards.clearScoreboards();
          topPlayers.value = [];
          finalStandings.value = [];
          personalOutcome.value = null;
          kickedMessage.value = reason || 'Removed from room';
          joinError.value = reason || 'Removed from room';
        },
        GameEnded: (totalRoundsCount, finalLeaderboard) => {
          stopUiTimer();
          status.value = RoomStatus.Finished;
          totalRounds.value = totalRoundsCount;
          finalStandings.value = finalLeaderboard;
          topPlayers.value = finalLeaderboard;
          void scoreboards.fetchFullScoreboards();
        },
      }),
    );

    unsubscribers.push(
      gameHubClient.onReconnecting(() => {
        reconnecting.value = true;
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
        if (kickedMessage.value || !joinedRoomCode.value || !joinedDisplayName.value) {
          return;
        }
        try {
          await gameHubClient.joinRoomAsPlayer(
            joinedRoomCode.value,
            playerSessionId,
            joinedDisplayName.value,
          );
        } catch (err) {
          joinError.value =
            err instanceof Error ? err.message : 'Failed to resync room after reconnect.';
        }
      }),
    );
  }

  function handleLeaveRoom(): void {
    stopUiTimer();
    clearSavedActiveRoom();
    joinedRoomCode.value = null;
    currentRoundId.value = null;
    currentTitleMask.value = '';
    currentArtistMask.value = '';
    roundNumber.value = 0;
    gameRoundNumber.value = 0;
    songNumber.value = 0;
    scoreboards.clearScoreboards();
    finalStandings.value = [];
    personalOutcome.value = null;
    hasSolvedTitle.value = false;
    hasSolvedArtist.value = false;
    callerTotalScore.value = 0;
    callerRoundScore.value = 0;
    callerSongScore.value = 0;
    roundsSolvedCount.value = 0;
    solvedRoundIds.clear();
    void router.replace({ name: 'play' });
  }

  function handleAdoptedDisplayName(displayName: string): void {
    joinedDisplayName.value = displayName;
    globalThis.localStorage?.setItem(PLAYER_DISPLAY_NAME_KEY, displayName);
    if (joinedRoomCode.value) {
      saveActiveRoom(joinedRoomCode.value, displayName);
    }
  }

  function clearPendingClaimFlag(): void {
    globalThis.sessionStorage?.removeItem(PENDING_GUEST_CLAIM_KEY);
  }

  onScopeDispose(() => {
    stopUiTimer();
    for (const unsubscribe of unsubscribers) {
      unsubscribe();
    }
    unsubscribers.length = 0;
  });

  return {
    playerSessionId,
    joining,
    joinError,
    kickedMessage,
    joinedRoomCode,
    joinedDisplayName,
    status,
    roundNumber,
    totalRounds,
    gameRoundNumber,
    songsPerRound,
    songNumber,
    effectiveSongsInRound,
    roundPlaylistName,
    currentRoundId,
    currentTitleMask,
    currentArtistMask,
    durationMs,
    hasSolvedTitle,
    hasSolvedArtist,
    hasSolvedCurrentRound,
    callerTotalScore,
    callerRoundScore,
    personalOutcome,
    roundsSolvedCount,
    topPlayers,
    reconnecting,
    timeRemainingMs,
    progressPercent,
    primaryPlacementRank,
    secondaryPlacementRank,
    finalRank,
    ...scoreboards,
    registerHubListeners,
    joinRoom,
    handleLeaveRoom,
    handleAdoptedDisplayName,
    clearPendingClaimFlag,
  };
}
