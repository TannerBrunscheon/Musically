import { computed, ref } from 'vue';
import type { RouteLocationNormalizedLoaded, Router } from 'vue-router';
import { useRoundElapsedTimer } from '@/composables/useGameTimers';
import { gameHubClient } from '@/services/gameHubClient';
import type { useAuthStore } from '@/stores/useAuthStore';
import {
  type GuessRejectedFeedback,
  type PlayerSolveOutcome,
  type PlayerSummaryDto,
  type RoomScoreboardsDto,
  RoomStatus,
  type RoomSyncSnapshotDto,
  type RoundSummaryInfo,
  ScoringMode,
  type SongContextDto,
  type SummaryDetailsDto,
} from '@/types/game';
import { fetchSuggestedGuestUsername, generateLocalMusicGuestName } from '@/utils/guestNames';
import { applyRevealsToDualMasks, DEFAULT_ROUND_DURATION_MS } from '@/utils/maskUtils';
import {
  getOrCreatePlayerSessionId,
  HttpError,
  normalizeRoomCode,
} from '@/utils/sessionStorage';

type AuthStore = ReturnType<typeof useAuthStore>;

const PLAYER_DISPLAY_NAME_KEY = 'musically.playerDisplayName';
const ACTIVE_PLAYER_ROOM_KEY = 'musically.activePlayerRoom';
const PENDING_GUEST_CLAIM_KEY = 'musically.pendingGuestClaim';
const COOLDOWN_TICK_MS = 50;

export interface SavedActiveRoom {
  roomCode: string;
  displayName: string;
}

function readSavedActiveRoom(): SavedActiveRoom | null {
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

function saveActiveRoom(code: string, name: string): void {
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

export function usePlayerRoom(
  route: RouteLocationNormalizedLoaded,
  router: Router,
  authStore: AuthStore,
) {
  const playerSessionId = getOrCreatePlayerSessionId();

  // Join form state
  const roomCodeInput = ref('');
  const displayNameInput = ref('');
  const nameEditedByUser = ref(false);
  const shufflingName = ref(false);
  const joining = ref(false);
  const joinError = ref<string | null>(null);

  // Joined room state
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
  const topPlayers = ref<PlayerSummaryDto[]>([]);
  const roundSummary = ref<RoundSummaryInfo | null>(null);
  const stageSummary = ref<SummaryDetailsDto | null>(null);
  const fullScoreboards = ref<RoomScoreboardsDto | null>(null);
  const finalStandings = ref<PlayerSummaryDto[]>([]);

  // Guess & claim feedback
  const guessInput = ref('');
  const submittingGuess = ref(false);
  const personalOutcome = ref<PlayerSolveOutcome | null>(null);
  const rejectedFeedback = ref<GuessRejectedFeedback | null>(null);
  const cooldownTotalMs = ref(1000);
  const cooldownRemainingMs = ref(0);
  const roundsSolvedCount = ref(0);
  const solvedRoundIds = new Set<string>();
  const reconnecting = ref(false);
  const claimingStats = ref(false);
  const claimResultMessage = ref<string | null>(null);
  const claimErrorMessage = ref<string | null>(null);

  let cooldownTimerId: ReturnType<typeof setInterval> | null = null;
  let cooldownEndsAtMs = 0;
  let deferredJoinAfterClaim: SavedActiveRoom | null = null;
  const unsubscribers: Array<() => void> = [];

  const { startUiTimer, stopUiTimer } = useRoundElapsedTimer(status, elapsedMs, durationMs);

  const timeRemainingMs = computed(() => Math.max(0, durationMs.value - elapsedMs.value));
  const progressPercent = computed(() => {
    if (durationMs.value <= 0) {
      return 0;
    }
    return Math.min(100, Math.max(0, Math.round((elapsedMs.value / durationMs.value) * 100)));
  });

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
      status.value === RoomStatus.Playing &&
      !hasSolvedCurrentRound.value &&
      cooldownRemainingMs.value <= 0 &&
      !submittingGuess.value &&
      Boolean(currentRoundId.value) &&
      guessInput.value.trim().length > 0,
  );

  const primaryBoardTitle = computed(
    () =>
      fullScoreboards.value?.primaryTitle ??
      stageSummary.value?.primaryTitle ??
      (status.value === RoomStatus.SongSummary
        ? `Song ${songNumber.value || 1} Results`
        : `Round ${gameRoundNumber.value || roundNumber.value} Results`),
  );
  const secondaryBoardTitle = computed(
    () =>
      fullScoreboards.value?.secondaryTitle ??
      stageSummary.value?.secondaryTitle ??
      (status.value === RoomStatus.SongSummary
        ? `Round ${gameRoundNumber.value || 1} Standings`
        : 'Overall Game Standings'),
  );
  const primaryBoardPlayers = computed<PlayerSummaryDto[]>(
    () =>
      fullScoreboards.value?.primaryLeaderboard ??
      stageSummary.value?.primaryTop ??
      roundSummary.value?.leaderboard ??
      topPlayers.value,
  );
  const secondaryBoardPlayers = computed<PlayerSummaryDto[]>(
    () =>
      fullScoreboards.value?.secondaryLeaderboard ??
      stageSummary.value?.secondaryTop ??
      (finalStandings.value.length > 0 ? finalStandings.value : topPlayers.value),
  );

  function findPlayerRank(list: readonly PlayerSummaryDto[]): number | null {
    const target = joinedDisplayName.value.trim().toLowerCase();
    if (!target) {
      return null;
    }
    const idx = list.findIndex((p) => p.displayName.trim().toLowerCase() === target);
    return idx >= 0 ? idx + 1 : null;
  }

  const primaryPlacementRank = computed(() => findPlayerRank(primaryBoardPlayers.value));
  const secondaryPlacementRank = computed(() => findPlayerRank(secondaryBoardPlayers.value));
  const finalRank = computed(() => {
    const list =
      secondaryBoardPlayers.value.length > 0 ? secondaryBoardPlayers.value : topPlayers.value;
    return findPlayerRank(list);
  });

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

  async function fetchFullScoreboards(): Promise<void> {
    if (!joinedRoomCode.value) {
      return;
    }
    try {
      fullScoreboards.value = await gameHubClient.getRoomScoreboards(joinedRoomCode.value);
    } catch {
      // Fall back to compact broadcast top list if direct RPC transiently fails.
    }
  }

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

    if (snapshot.summaryDetails) {
      stageSummary.value = snapshot.summaryDetails;
      roundSummary.value = {
        roundId: snapshot.summaryDetails.roundId,
        title: snapshot.summaryDetails.songTitle,
        artist: snapshot.summaryDetails.songArtist,
        albumArtUrl: snapshot.summaryDetails.albumArtUrl,
        leaderboard: snapshot.summaryDetails.primaryTop,
      };
    }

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
      void fetchFullScoreboards();
    }
    if (snapshot.status === RoomStatus.Finished) {
      finalStandings.value = snapshot.topPlayers;
      void fetchFullScoreboards();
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
          rejectedFeedback.value = null;
          roundSummary.value = null;
          stageSummary.value = null;
          fullScoreboards.value = null;
          callerSongScore.value = 0;
          guessInput.value = '';
          stopCooldownTimer();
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
            rejectedFeedback.value = null;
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
          rejectedFeedback.value = null;
          guessInput.value = '';
          stopCooldownTimer();
          solvedRoundIds.add(roundId);
          roundsSolvedCount.value = solvedRoundIds.size;
        },
        GuessRejected: (roundId, reason, cooldownMs) => {
          if (currentRoundId.value && roundId !== currentRoundId.value) {
            return;
          }
          rejectedFeedback.value = { roundId, reason, cooldownMs };
          if (cooldownMs > 0) {
            startCooldown(cooldownMs);
          }
        },
        RoundEnded: (roundId, title, artist, albumArtUrl, leaderboard) => {
          stopUiTimer();
          stopCooldownTimer();
          if (status.value !== RoomStatus.Finished && status.value !== RoomStatus.SongSummary) {
            status.value = RoomStatus.RoundSummary;
          }
          roundSummary.value = { roundId, title, artist, albumArtUrl, leaderboard };
          topPlayers.value = leaderboard;
        },
        StageSummaryUpdated: (summary: SummaryDetailsDto) => {
          stopUiTimer();
          stopCooldownTimer();
          status.value = summary.status;
          gameRoundNumber.value = summary.gameRoundNumber;
          totalRounds.value = summary.totalGameRounds;
          songNumber.value = summary.songNumber;
          effectiveSongsInRound.value = summary.effectiveSongsInRound;
          roundPlaylistName.value = summary.roundPlaylistName;
          scoringMode.value = summary.scoringMode;
          stageSummary.value = summary;
          roundSummary.value = {
            roundId: summary.roundId,
            title: summary.songTitle,
            artist: summary.songArtist,
            albumArtUrl: summary.albumArtUrl,
            leaderboard: summary.primaryTop,
          };
          topPlayers.value = summary.secondaryTop;
          if (summary.status === RoomStatus.Finished) {
            finalStandings.value = summary.secondaryTop;
          }
          void fetchFullScoreboards();
        },
        GameEnded: (totalRoundsCount, finalLeaderboard) => {
          stopUiTimer();
          stopCooldownTimer();
          status.value = RoomStatus.Finished;
          totalRounds.value = totalRoundsCount;
          finalStandings.value = finalLeaderboard;
          topPlayers.value = finalLeaderboard;
          void fetchFullScoreboards();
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
        if (!joinedRoomCode.value || !joinedDisplayName.value) {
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

  async function handleSubmitGuess(): Promise<void> {
    if (!joinedRoomCode.value || !currentRoundId.value || !canSubmitGuess.value) {
      return;
    }
    const text = guessInput.value.trim();
    if (!text) {
      return;
    }

    submittingGuess.value = true;
    rejectedFeedback.value = null;

    try {
      await gameHubClient.submitGuess(
        joinedRoomCode.value,
        playerSessionId,
        currentRoundId.value,
        text,
      );
    } catch (err) {
      rejectedFeedback.value = {
        roundId: currentRoundId.value,
        reason: err instanceof Error ? err.message : 'Failed to submit guess.',
        cooldownMs: 0,
      };
    } finally {
      submittingGuess.value = false;
    }
  }

  async function handleShuffleGuestName(): Promise<void> {
    shufflingName.value = true;
    nameEditedByUser.value = false;
    try {
      displayNameInput.value = await fetchSuggestedGuestUsername(roomCodeInput.value);
    } finally {
      shufflingName.value = false;
    }
  }

  function handleSignUpAndClaim(): void {
    try {
      globalThis.sessionStorage?.setItem(PENDING_GUEST_CLAIM_KEY, 'true');
    } catch {
      // Ignore storage quota errors.
    }
    authStore.login(route.fullPath || '/play');
  }

  async function handleInlineClaim(adoptGuestDisplayName = false): Promise<void> {
    claimingStats.value = true;
    claimResultMessage.value = null;
    claimErrorMessage.value = null;

    try {
      const res = await authStore.claimGuest(playerSessionId, adoptGuestDisplayName);
      if (res.displayName) {
        joinedDisplayName.value = res.displayName;
        displayNameInput.value = res.displayName;
        globalThis.localStorage?.setItem(PLAYER_DISPLAY_NAME_KEY, res.displayName);
        if (joinedRoomCode.value) {
          saveActiveRoom(joinedRoomCode.value, res.displayName);
        }
      }
      claimResultMessage.value = res.displayName
        ? `Saved username '${res.displayName}' and claimed ${res.claimedRooms} room(s) and ${res.claimedRoundResults} round result(s) to your profile.`
        : `Claimed ${res.claimedRooms} room(s) and ${res.claimedRoundResults} round result(s) to your profile.`;
    } catch (err) {
      if (err instanceof HttpError && err.status === 429) {
        claimErrorMessage.value = 'Rate limit reached — please wait a minute before retrying.';
      } else {
        claimErrorMessage.value =
          err instanceof Error ? err.message : 'Unable to claim guest stats.';
      }
    } finally {
      claimingStats.value = false;
    }
  }

  function handleLeaveRoom(): void {
    stopUiTimer();
    stopCooldownTimer();
    clearSavedActiveRoom();
    joinedRoomCode.value = null;
    currentRoundId.value = null;
    currentTitleMask.value = '';
    currentArtistMask.value = '';
    roundNumber.value = 0;
    gameRoundNumber.value = 0;
    songNumber.value = 0;
    roundSummary.value = null;
    stageSummary.value = null;
    fullScoreboards.value = null;
    finalStandings.value = [];
    personalOutcome.value = null;
    rejectedFeedback.value = null;
    hasSolvedTitle.value = false;
    hasSolvedArtist.value = false;
    callerTotalScore.value = 0;
    callerRoundScore.value = 0;
    callerSongScore.value = 0;
    roundsSolvedCount.value = 0;
    solvedRoundIds.clear();
    claimResultMessage.value = null;
    claimErrorMessage.value = null;
    void router.replace({ name: 'play' });
  }

  async function processPendingGuestClaimAndRejoin(): Promise<void> {
    globalThis.sessionStorage?.removeItem(PENDING_GUEST_CLAIM_KEY);
    await handleInlineClaim(true);
    const pendingRoom = deferredJoinAfterClaim;
    deferredJoinAfterClaim = null;
    if (pendingRoom && !joinedRoomCode.value) {
      const targetName = authStore.displayName || pendingRoom.displayName;
      await joinRoom(pendingRoom.roomCode, targetName);
    }
  }

  function handleAuthStateChange(initialized: boolean, authenticated: boolean): void {
    if (!initialized) {
      return;
    }
    if (globalThis.sessionStorage?.getItem(PENDING_GUEST_CLAIM_KEY) === 'true') {
      if (authenticated) {
        void processPendingGuestClaimAndRejoin();
      } else {
        globalThis.sessionStorage?.removeItem(PENDING_GUEST_CLAIM_KEY);
        const pendingRoom = deferredJoinAfterClaim;
        deferredJoinAfterClaim = null;
        if (pendingRoom && !joinedRoomCode.value) {
          void joinRoom(pendingRoom.roomCode, pendingRoom.displayName);
        }
      }
    }
  }

  function mount(): void {
    registerHubListeners();

    const savedName = globalThis.localStorage?.getItem(PLAYER_DISPLAY_NAME_KEY);
    const hasSavedGuestName = Boolean(
      savedName && savedName.trim() && savedName.trim() !== 'Player',
    );
    if (!displayNameInput.value.trim()) {
      if (authStore.displayName) {
        displayNameInput.value = authStore.displayName;
      } else if (hasSavedGuestName && savedName) {
        displayNameInput.value = savedName;
      } else {
        displayNameInput.value = generateLocalMusicGuestName();
        void fetchSuggestedGuestUsername(roomCodeInput.value).then((suggested) => {
          if (!authStore.isAuthenticated && !nameEditedByUser.value && !joinedRoomCode.value) {
            displayNameInput.value = suggested;
          }
        });
      }
    }

    const routeCode =
      typeof route.params.roomCode === 'string' ? normalizeRoomCode(route.params.roomCode) : '';
    const activeSaved = readSavedActiveRoom();
    const hasPendingClaim = globalThis.sessionStorage?.getItem(PENDING_GUEST_CLAIM_KEY) === 'true';
    if (activeSaved && (!routeCode || routeCode === activeSaved.roomCode)) {
      roomCodeInput.value = activeSaved.roomCode;
      displayNameInput.value = activeSaved.displayName;
      if (hasPendingClaim) {
        deferredJoinAfterClaim = activeSaved;
        if (authStore.initialized && authStore.isAuthenticated) {
          void processPendingGuestClaimAndRejoin();
        }
      } else {
        void joinRoom(activeSaved.roomCode, activeSaved.displayName);
      }
    }
  }

  function cleanup(): void {
    stopUiTimer();
    stopCooldownTimer();
    for (const unsubscribe of unsubscribers) {
      unsubscribe();
    }
    unsubscribers.length = 0;
  }

  return {
    roomCodeInput,
    displayNameInput,
    nameEditedByUser,
    shufflingName,
    joining,
    joinError,
    joinedRoomCode,
    joinedDisplayName,
    status,
    roundNumber,
    totalRounds,
    gameRoundNumber,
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
    topPlayers,
    roundSummary,
    fullScoreboards,
    guessInput,
    submittingGuess,
    personalOutcome,
    rejectedFeedback,
    cooldownRemainingMs,
    roundsSolvedCount,
    reconnecting,
    claimingStats,
    claimResultMessage,
    claimErrorMessage,
    timeRemainingMs,
    progressPercent,
    cooldownPercent,
    canSubmitGuess,
    primaryBoardTitle,
    secondaryBoardTitle,
    primaryBoardPlayers,
    secondaryBoardPlayers,
    primaryPlacementRank,
    secondaryPlacementRank,
    finalRank,
    handleJoinSubmit: () => joinRoom(roomCodeInput.value, displayNameInput.value),
    handleSubmitGuess,
    handleShuffleGuestName,
    handleSignUpAndClaim,
    handleInlineClaim,
    handleLeaveRoom,
    handleAuthStateChange,
    mount,
    cleanup,
  };
}
