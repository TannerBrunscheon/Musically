<script setup lang="ts">
import { computed, onMounted, onUnmounted, ref, watch } from 'vue';
import { useRoute, useRouter } from 'vue-router';
import LeaderboardPanel from '@/components/LeaderboardPanel.vue';
import RevealBoard from '@/components/RevealBoard.vue';
import { gameHubClient } from '@/services/gameHubClient';
import { useAuthStore } from '@/stores/useAuthStore';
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
import { applyRevealsToDualMasks, DEFAULT_ROUND_DURATION_MS, formatDurationMs } from '@/utils/maskUtils';
import {
  getOrCreatePlayerSessionId,
  HttpError,
  normalizeRoomCode,
} from '@/utils/sessionStorage';

const PLAYER_DISPLAY_NAME_KEY = 'musically.playerDisplayName';
const ACTIVE_PLAYER_ROOM_KEY = 'musically.activePlayerRoom';
const PENDING_GUEST_CLAIM_KEY = 'musically.pendingGuestClaim';
const UI_TICK_MS = 250;
const COOLDOWN_TICK_MS = 50;

interface SavedActiveRoom {
  roomCode: string;
  displayName: string;
}

const route = useRoute();
const router = useRouter();
const authStore = useAuthStore();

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

// Round & Guess feedback
const guessInput = ref('');
const submittingGuess = ref(false);
const personalOutcome = ref<PlayerSolveOutcome | null>(null);
const rejectedFeedback = ref<GuessRejectedFeedback | null>(null);
const cooldownTotalMs = ref(1000);
const cooldownRemainingMs = ref(0);
const roundsSolvedCount = ref(0);
const solvedRoundIds = new Set<string>();

// Connection & claim state
const reconnecting = ref(false);
const claimingStats = ref(false);
const claimResultMessage = ref<string | null>(null);
const claimErrorMessage = ref<string | null>(null);

let uiTimerId: ReturnType<typeof setInterval> | null = null;
let cooldownTimerId: ReturnType<typeof setInterval> | null = null;
let lastUiTickAtMs = 0;
let cooldownEndsAtMs = 0;
const unsubscribers: Array<() => void> = [];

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
  return Math.min(100, Math.max(0, Math.round((cooldownRemainingMs.value / cooldownTotalMs.value) * 100)));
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

const guessPlaceholder = computed(() => {
  if (hasSolvedTitle.value && !hasSolvedArtist.value) {
    return 'Song solved! Now guess the artist...';
  }
  if (!hasSolvedTitle.value && hasSolvedArtist.value) {
    return 'Artist solved! Now guess the song title...';
  }
  return 'Guess song title or artist...';
});

const rejectedMessage = computed(() => {
  const reason = rejectedFeedback.value?.reason;
  if (!reason) {
    return '';
  }
  if (reason === 'AlreadySolvedTitle') {
    return 'You already solved the song title — now guess the artist!';
  }
  if (reason === 'AlreadySolvedArtist') {
    return 'You already solved the artist — now guess the song title!';
  }
  if (reason === 'WrongGuess') {
    return 'Not quite — try again after cooldown.';
  }
  return reason;
});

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
  const list = secondaryBoardPlayers.value.length > 0 ? secondaryBoardPlayers.value : topPlayers.value;
  return findPlayerRank(list);
});

async function fetchFullScoreboards(): Promise<void> {
  if (!joinedRoomCode.value) {
    return;
  }
  try {
    fullScoreboards.value = await gameHubClient.getRoomScoreboards(joinedRoomCode.value);
  } catch {
    // Keep broadcast top preview if direct fetch transiently fails.
  }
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

function stopUiTimer(): void {
  if (uiTimerId !== null) {
    clearInterval(uiTimerId);
    uiTimerId = null;
  }
}

function stopCooldownTimer(): void {
  if (cooldownTimerId !== null) {
    clearInterval(cooldownTimerId);
    cooldownTimerId = null;
  }
  cooldownRemainingMs.value = 0;
}

function startUiTimer(): void {
  stopUiTimer();
  lastUiTickAtMs = Date.now();
  uiTimerId = setInterval(() => {
    if (status.value !== RoomStatus.Playing) {
      return;
    }
    const now = Date.now();
    const delta = Math.max(0, now - lastUiTickAtMs);
    lastUiTickAtMs = now;
    elapsedMs.value = Math.min(durationMs.value, elapsedMs.value + delta);
  }, UI_TICK_MS);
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
      RoundStarted: (roundId, roundNum, total, initialTitleMask, initialArtistMask, roundDurationMs) => {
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
          const updated = applyRevealsToDualMasks(currentTitleMask.value, currentArtistMask.value, reveals);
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
        joinError.value = err instanceof Error ? err.message : 'Failed to resync room after reconnect.';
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

async function handleJoinSubmit(): Promise<void> {
  await joinRoom(roomCodeInput.value, displayNameInput.value);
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
      claimErrorMessage.value = err instanceof Error ? err.message : 'Unable to claim guest stats.';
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

watch(
  () => route.params.roomCode,
  (param) => {
    if (typeof param === 'string' && param.trim()) {
      roomCodeInput.value = normalizeRoomCode(param);
    }
  },
  { immediate: true },
);

watch(
  () => authStore.displayName,
  (name) => {
    if (name && (!displayNameInput.value.trim() || (!nameEditedByUser.value && !joinedRoomCode.value))) {
      displayNameInput.value = name;
    }
  },
  { immediate: true },
);

let deferredJoinAfterClaim: SavedActiveRoom | null = null;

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

watch(
  () => [authStore.initialized, authStore.isAuthenticated] as const,
  ([initialized, authenticated]) => {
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
  },
  { immediate: true },
);

onMounted(() => {
  registerHubListeners();

  const savedName = globalThis.localStorage?.getItem(PLAYER_DISPLAY_NAME_KEY);
  const hasSavedGuestName = Boolean(savedName && savedName.trim() && savedName.trim() !== 'Player');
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

  const routeCode = typeof route.params.roomCode === 'string' ? normalizeRoomCode(route.params.roomCode) : '';
  const activeSaved = readSavedActiveRoom();
  const hasPendingClaim = globalThis.sessionStorage?.getItem(PENDING_GUEST_CLAIM_KEY) === 'true';
  if (activeSaved && (!routeCode || routeCode === activeSaved.roomCode)) {
    roomCodeInput.value = activeSaved.roomCode;
    displayNameInput.value = activeSaved.displayName;
    if (hasPendingClaim) {
      // Wait for post-login guest claim + username adoption BEFORE reconnecting to SignalR.
      deferredJoinAfterClaim = activeSaved;
      if (authStore.initialized && authStore.isAuthenticated) {
        void processPendingGuestClaimAndRejoin();
      }
    } else {
      void joinRoom(activeSaved.roomCode, activeSaved.displayName);
    }
  }
});

onUnmounted(() => {
  stopUiTimer();
  stopCooldownTimer();
  for (const unsubscribe of unsubscribers) {
    unsubscribe();
  }
  unsubscribers.length = 0;
});

defineExpose({
  joinedRoomCode,
  joinedDisplayName,
  status,
  gameRoundNumber,
  songNumber,
  effectiveSongsInRound,
  fullScoreboards,
  primaryPlacementRank,
  secondaryPlacementRank,
});
</script>

<template>
  <div class="mx-auto w-100" style="max-width: 46rem">
    <!-- Guest-First Join Form -->
    <section v-if="!joinedRoomCode" class="ms-card p-4 p-md-5 mx-auto my-2" style="max-width: 34rem">
      <div class="text-center mb-4">
        <i class="bi bi-controller display-5 text-warning"></i>
        <h1 class="h3 fw-bold mt-2 mb-1">Join a Game</h1>
        <p class="text-secondary small mb-0">
          Play immediately as a guest — no account needed.
        </p>
      </div>

      <div v-if="joinError" class="alert alert-danger py-2 small">
        <i class="bi bi-exclamation-triangle-fill me-2"></i>{{ joinError }}
      </div>

      <form class="d-flex flex-column gap-3" @submit.prevent="handleJoinSubmit">
        <div>
          <label for="playerRoomCode" class="form-label small text-uppercase text-secondary fw-semibold">
            Room Code
          </label>
          <input
            id="playerRoomCode"
            v-model="roomCodeInput"
            type="text"
            maxlength="12"
            required
            autocomplete="off"
            autocapitalize="characters"
            placeholder="ABCD"
            class="form-control form-control-lg bg-dark text-light border-secondary ms-room-code text-uppercase"
          />
        </div>

        <div>
          <label for="playerDisplayName" class="form-label small text-uppercase text-secondary fw-semibold">
            Your Username
          </label>
          <div class="input-group input-group-lg">
            <input
              id="playerDisplayName"
              v-model="displayNameInput"
              type="text"
              maxlength="40"
              required
              autocomplete="nickname"
              placeholder="e.g. VinylFox"
              class="form-control bg-dark text-light border-secondary"
              @input="nameEditedByUser = true"
            />
            <button
              v-if="!authStore.isAuthenticated"
              type="button"
              class="btn btn-outline-secondary"
              title="Roll a random music username"
              :disabled="shufflingName || joining"
              @click="handleShuffleGuestName"
            >
              <span v-if="shufflingName" class="spinner-border spinner-border-sm"></span>
              <i v-else class="bi bi-shuffle"></i>
            </button>
          </div>
          <div v-if="!authStore.isAuthenticated" class="form-text text-secondary">
            Unique music-themed guest name generated for you — edit or shuffle anytime.
          </div>
        </div>

        <button
          type="submit"
          class="btn btn-warning btn-lg fw-bold text-dark mt-1"
          :disabled="joining"
        >
          <span v-if="joining" class="spinner-border spinner-border-sm me-2"></span>
          <i v-else class="bi bi-play-fill me-1"></i>Join Room
        </button>
      </form>

      <div
        v-if="!authStore.isAuthenticated"
        class="mt-4 pt-3 border-top border-secondary-subtle text-center"
      >
        <p class="text-secondary small mb-2">
          Want your solves and points tracked on your lifetime profile?
        </p>
        <button
          type="button"
          class="btn btn-sm btn-outline-light"
          @click="authStore.login(route.fullPath || '/play')"
        >
          <i class="bi bi-box-arrow-in-right me-1"></i>Sign in to Save Stats
        </button>
      </div>
    </section>

    <!-- Active Player Game Shell -->
    <div v-else class="d-flex flex-column gap-3">
      <!-- Status Header -->
      <section class="ms-card p-3">
        <div class="d-flex justify-content-between align-items-center flex-wrap gap-2">
          <div class="d-flex align-items-center gap-2 flex-wrap">
            <span class="badge text-bg-warning text-dark ms-room-code px-2 py-1">
              {{ joinedRoomCode }}
            </span>
            <span class="fw-semibold">{{ joinedDisplayName }}</span>
            <span v-if="gameRoundNumber > 0 || roundNumber > 0" class="badge text-bg-dark border border-secondary">
              Round {{ gameRoundNumber || roundNumber }}/{{ totalRounds }}
              <span class="text-info ms-1">&middot; Song {{ songNumber || 1 }}/{{ effectiveSongsInRound }}</span>
            </span>
            <span v-if="roundPlaylistName" class="badge text-bg-dark border border-secondary-subtle text-secondary">
              {{ roundPlaylistName }}
            </span>
          </div>

          <div class="d-flex align-items-center gap-2">
            <span v-if="reconnecting" class="badge text-bg-warning text-dark">
              <i class="bi bi-wifi-off me-1"></i>Reconnecting...
            </span>
            <span class="badge text-bg-primary fs-6">
              {{ callerTotalScore.toLocaleString() }} pts
            </span>
            <button
              type="button"
              class="btn btn-sm btn-outline-secondary"
              title="Leave room"
              @click="handleLeaveRoom"
            >
              <i class="bi bi-door-open"></i>
            </button>
          </div>
        </div>
      </section>

      <!-- LOBBY -->
      <section v-if="status === RoomStatus.Lobby" class="ms-card p-4 text-center">
        <div class="mb-3">
          <i class="bi bi-headphones display-4 text-warning"></i>
        </div>
        <h2 class="h4 fw-bold mb-2">You're In!</h2>
        <p class="text-secondary mb-0">
          Keep your eyes on this screen and your ears on the host's speakers. The host will start
          Round 1 shortly.
        </p>
      </section>

      <!-- BUFFERING -->
      <section v-else-if="status === RoomStatus.Buffering" class="ms-card p-4 text-center">
        <div class="spinner-border text-warning mb-3" role="status"></div>
        <h2 class="h5 fw-bold mb-1">Get Ready for Round {{ roundNumber + 1 }}</h2>
        <p class="text-secondary small mb-0">Host is cueing up the next track...</p>
      </section>

      <!-- PLAYING / PAUSED -->
      <template v-else-if="status === RoomStatus.Playing || status === RoomStatus.Paused">
        <div v-if="status === RoomStatus.Paused" class="alert alert-warning mb-0 fw-semibold">
          <i class="bi bi-pause-circle-fill me-2"></i>
          Round paused — waiting for host audio to resume.
        </div>

        <section class="ms-card p-3 p-md-4 d-flex flex-column gap-3">
          <div class="d-flex justify-content-between align-items-center">
            <span class="small text-uppercase text-secondary fw-semibold">
              Guess Song Title &amp; Artist (Any Order)
            </span>
            <span class="fw-bold font-monospace">
              {{ formatDurationMs(timeRemainingMs) }}
            </span>
          </div>

          <div class="progress bg-dark" style="height: 0.45rem">
            <div
              class="progress-bar"
              :class="status === RoomStatus.Paused ? 'bg-warning' : 'bg-info'"
              role="progressbar"
              :style="{ width: `${progressPercent}%` }"
              :aria-valuenow="progressPercent"
              aria-valuemin="0"
              aria-valuemax="100"
            ></div>
          </div>

          <div class="d-flex flex-column gap-3">
            <div>
              <div class="d-flex justify-content-between align-items-center mb-1">
                <span class="small text-uppercase text-secondary fw-semibold">
                  <i class="bi bi-music-note me-1"></i>Song Title
                </span>
                <span v-if="hasSolvedTitle" class="badge text-bg-success">
                  <i class="bi bi-check-lg me-1"></i>Solved
                  <template v-if="personalOutcome?.titleSolve">
                    +{{ personalOutcome.titleSolve.pointsAwarded }} pts (#{{ personalOutcome.titleSolve.rankInRound }})
                  </template>
                </span>
              </div>
              <RevealBoard
                :mask="currentTitleMask"
                label="Song title reveal board"
                :is-paused="status === RoomStatus.Paused"
                :solved="hasSolvedTitle"
              />
            </div>

            <div>
              <div class="d-flex justify-content-between align-items-center mb-1">
                <span class="small text-uppercase text-secondary fw-semibold">
                  <i class="bi bi-person-fill me-1"></i>Artist
                </span>
                <span v-if="hasSolvedArtist" class="badge text-bg-success">
                  <i class="bi bi-check-lg me-1"></i>Solved
                  <template v-if="personalOutcome?.artistSolve">
                    +{{ personalOutcome.artistSolve.pointsAwarded }} pts (#{{ personalOutcome.artistSolve.rankInRound }})
                  </template>
                </span>
              </div>
              <RevealBoard
                :mask="currentArtistMask"
                label="Artist reveal board"
                :is-paused="status === RoomStatus.Paused"
                :solved="hasSolvedArtist"
              />
            </div>
          </div>

          <!-- Celebratory Solve Outcome (once BOTH Title & Artist are solved) -->
          <div
            v-if="hasSolvedCurrentRound"
            class="alert alert-success mb-0 d-flex justify-content-between align-items-center flex-wrap gap-2"
          >
            <div>
              <div class="fw-bold fs-5">
                <i class="bi bi-check-circle-fill me-2"></i>Nailed both Title &amp; Artist!
              </div>
              <div v-if="personalOutcome" class="small">
                Round points earned: <strong>+{{ personalOutcome.pointsAwarded }} pts</strong>
              </div>
            </div>
            <div v-if="personalOutcome" class="text-end">
              <div class="fs-4 fw-bold">+{{ personalOutcome.pointsAwarded }} pts</div>
              <div class="small">Total: {{ personalOutcome.totalScore.toLocaleString() }} pts</div>
            </div>
          </div>

          <!-- Guess Input & Cooldown -->
          <form v-else class="d-flex flex-column gap-2" @submit.prevent="handleSubmitGuess">
            <div class="input-group input-group-lg">
              <input
                v-model="guessInput"
                type="text"
                autocomplete="off"
                autocorrect="off"
                spellcheck="false"
                :placeholder="guessPlaceholder"
                class="form-control bg-dark text-light border-secondary"
                :disabled="status !== RoomStatus.Playing"
              />
              <button
                type="submit"
                class="btn btn-warning fw-bold text-dark px-4"
                :disabled="!canSubmitGuess"
              >
                <span v-if="submittingGuess" class="spinner-border spinner-border-sm"></span>
                <span v-else>Guess</span>
              </button>
            </div>

            <div v-if="cooldownRemainingMs > 0" class="d-flex flex-column gap-1">
              <div class="ms-cooldown-track" role="progressbar" :aria-valuenow="cooldownPercent">
                <div class="ms-cooldown-fill" :style="{ width: `${cooldownPercent}%` }"></div>
              </div>
              <div class="small text-warning">
                Cooldown: {{ (cooldownRemainingMs / 1000).toFixed(1) }}s
              </div>
            </div>

            <div v-if="rejectedFeedback" class="text-danger small fw-semibold">
              <i class="bi bi-x-circle me-1"></i>{{ rejectedMessage }}
            </div>
          </form>
        </section>
      </template>

      <!-- SONG SUMMARY / ROUND SUMMARY (Immediate dual leaderboards + placement) -->
      <section
        v-else-if="status === RoomStatus.SongSummary || status === RoomStatus.RoundSummary"
        class="ms-card p-4 d-flex flex-column gap-4"
      >
        <div class="d-flex align-items-center gap-3">
          <img
            v-if="roundSummary?.albumArtUrl"
            :src="roundSummary.albumArtUrl"
            :alt="roundSummary.title"
            class="ms-album-art"
          />
          <div v-else class="ms-album-placeholder">
            <i class="bi bi-music-note-beamed fs-2 text-warning"></i>
          </div>
          <div class="min-w-0">
            <div class="small text-uppercase text-warning fw-semibold">
              {{
                status === RoomStatus.SongSummary
                  ? `Round ${gameRoundNumber || 1} · Song ${songNumber || 1} Answer`
                  : `Round ${gameRoundNumber || roundNumber} Final Song`
              }}
            </div>
            <h2 class="h4 fw-bold mb-1 text-truncate">{{ roundSummary?.title || 'Round Complete' }}</h2>
            <div class="text-secondary text-truncate">{{ roundSummary?.artist || '' }}</div>
          </div>
        </div>

        <div class="ms-subcard p-3">
          <div class="row text-center g-2">
            <div class="col-4">
              <div class="small text-secondary">{{ status === RoomStatus.SongSummary ? 'Song Rank' : 'Round Rank' }}</div>
              <div class="fs-5 fw-bold text-info">
                {{ primaryPlacementRank ? `#${primaryPlacementRank}` : '—' }}
              </div>
            </div>
            <div class="col-4">
              <div class="small text-secondary">{{ status === RoomStatus.SongSummary ? 'Round Rank' : 'Game Rank' }}</div>
              <div class="fs-5 fw-bold text-warning">
                {{ secondaryPlacementRank ? `#${secondaryPlacementRank}` : '—' }}
              </div>
            </div>
            <div class="col-4">
              <div class="small text-secondary">Total Score</div>
              <div class="fs-5 fw-bold">{{ callerTotalScore.toLocaleString() }}</div>
            </div>
          </div>
          <div class="text-center mt-2 pt-2 border-top border-secondary-subtle small">
            <template v-if="personalOutcome">
              <span class="badge me-2" :class="personalOutcome.fullySolved ? 'text-bg-success' : 'text-bg-info'">
                +{{ personalOutcome.pointsAwarded }} song pts
              </span>
              <span class="text-secondary">
                Round: {{ callerRoundScore.toLocaleString() }} pts
              </span>
            </template>
            <template v-else-if="hasSolvedCurrentRound">
              <span class="text-success fw-semibold">You nailed that track!</span>
            </template>
            <template v-else>
              <span class="text-secondary">
                Next {{ status === RoomStatus.SongSummary ? 'song' : 'round' }} starting soon...
              </span>
            </template>
          </div>
        </div>

        <LeaderboardPanel
          :players="primaryBoardPlayers"
          :title="primaryBoardTitle"
          :max-entries="Math.max(15, primaryBoardPlayers.length)"
          show-last-round-points
          :highlight-display-name="joinedDisplayName"
        />

        <LeaderboardPanel
          :players="secondaryBoardPlayers"
          :title="secondaryBoardTitle"
          :max-entries="Math.max(15, secondaryBoardPlayers.length)"
          show-last-round-points
          :highlight-display-name="joinedDisplayName"
        />
      </section>

      <!-- FINISHED (Immediate dual leaderboards + final rank) -->
      <section v-else-if="status === RoomStatus.Finished" class="ms-card p-4 d-flex flex-column gap-4">
        <div class="text-center">
          <span class="badge text-bg-warning text-dark mb-2">Final Results</span>
          <h2 class="h3 fw-bold mb-1">Game Over!</h2>
          <p class="text-secondary small mb-0">{{ totalRounds }} rounds played</p>
        </div>

        <div class="ms-subcard p-3">
          <div class="row text-center g-2">
            <div class="col-4">
              <div class="small text-secondary">Final Rank</div>
              <div class="fs-4 fw-bold text-warning">
                {{ finalRank ? `#${finalRank}` : '—' }}
              </div>
            </div>
            <div class="col-4">
              <div class="small text-secondary">Game Score</div>
              <div class="fs-4 fw-bold">{{ callerTotalScore.toLocaleString() }}</div>
            </div>
            <div class="col-4">
              <div class="small text-secondary">Songs Solved</div>
              <div class="fs-4 fw-bold">{{ roundsSolvedCount }}</div>
            </div>
          </div>
        </div>

        <div class="ms-subcard p-3 d-flex justify-content-between align-items-center flex-wrap gap-2">
          <template v-if="!authStore.isAuthenticated">
            <div class="small text-secondary">
              Save this game to your permanent Musically profile!
            </div>
            <button
              type="button"
              class="btn btn-warning fw-bold text-dark"
              @click="handleSignUpAndClaim"
            >
              <i class="bi bi-trophy me-2"></i>Sign In &amp; Claim These Stats
            </button>
          </template>
          <template v-else>
            <div class="small text-secondary">
              Signed in as <strong class="text-light">{{ authStore.displayName }}</strong>. Link
              any guest history from this browser:
            </div>
            <button
              type="button"
              class="btn btn-outline-warning fw-semibold"
              :disabled="claimingStats"
              @click="handleInlineClaim(false)"
            >
              <span v-if="claimingStats" class="spinner-border spinner-border-sm me-2"></span>
              <i v-else class="bi bi-cloud-arrow-up me-1"></i>Claim These Stats
            </button>
          </template>
        </div>

        <div v-if="claimResultMessage" class="alert alert-success py-2 small mb-0">
          {{ claimResultMessage }}
        </div>
        <div v-if="claimErrorMessage" class="alert alert-warning py-2 small mb-0">
          {{ claimErrorMessage }}
        </div>

        <LeaderboardPanel
          :players="primaryBoardPlayers"
          :title="primaryBoardTitle"
          :max-entries="Math.max(15, primaryBoardPlayers.length)"
          show-last-round-points
          :highlight-display-name="joinedDisplayName"
        />

        <LeaderboardPanel
          :players="secondaryBoardPlayers"
          :title="secondaryBoardTitle"
          :max-entries="Math.max(15, secondaryBoardPlayers.length)"
          show-podium
          :highlight-display-name="joinedDisplayName"
        />

        <button type="button" class="btn btn-outline-light" @click="handleLeaveRoom">
          <i class="bi bi-arrow-left me-2"></i>Join Another Room
        </button>
      </section>
    </div>
  </div>
</template>
