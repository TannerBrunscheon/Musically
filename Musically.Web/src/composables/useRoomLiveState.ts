import { computed, shallowRef, type Ref } from 'vue';
import type {
  CharRevealDto,
  PlayerSummaryDto,
  RoomOptionsDto,
  RoomStatus,
  RoomSyncSnapshotDto,
  RoundThemeStateDto,
  ScoringMode,
  SongContextDto,
  SummaryDetailsDto,
} from '@/types/game';
import {
  RoomStatus as RoomStatusValues,
  ScoringMode as ScoringModeValues,
} from '@/types/game';
import {
  applyRevealsToDualMasks,
  DEFAULT_GAME_ROUNDS,
  DEFAULT_ROUND_DURATION_MS,
  DEFAULT_SONGS_PER_ROUND,
} from '@/utils/maskUtils';

export interface UseRoomLiveStateOptions {
  defaultTotalRounds?: number;
  defaultSongsPerRound?: number;
}

export interface RoundSummaryPayload {
  roundId: string;
  title: string;
  artist: string;
  albumArtUrl: string | null;
  leaderboard: PlayerSummaryDto[];
}

export interface LiveScoreboardTarget {
  roundSummary: Ref<RoundSummaryPayload | null>;
  applySummaryDetails: (summary: SummaryDetailsDto | null | undefined) => void;
  clearScoreboards: () => void;
}

/**
 * Shared reactive room state and SignalR delta/snapshot folding helpers used by Host, Player,
 * and Stage Display composables so no per-view composable re-implements mask, timer, or phase sync.
 */
export function useRoomLiveState(options: UseRoomLiveStateOptions = {}) {
  const initialTotalRounds = options.defaultTotalRounds ?? DEFAULT_GAME_ROUNDS;
  const initialSongsPerRound = options.defaultSongsPerRound ?? DEFAULT_SONGS_PER_ROUND;

  const roomCode = shallowRef<string | null>(null);
  const status = shallowRef<RoomStatus>(RoomStatusValues.Lobby);
  const roundNumber = shallowRef(0);
  const totalRounds = shallowRef(initialTotalRounds);
  const gameRoundNumber = shallowRef(0);
  const songsPerRound = shallowRef(initialSongsPerRound);
  const songNumber = shallowRef(0);
  const effectiveSongsInRound = shallowRef(initialSongsPerRound);
  const roundPlaylistName = shallowRef<string | null>(null);
  const scoringMode = shallowRef<ScoringMode>(ScoringModeValues.Absolute);
  const currentRoundId = shallowRef<string | null>(null);
  const currentTitleMask = shallowRef('');
  const currentArtistMask = shallowRef('');
  const elapsedMs = shallowRef(0);
  const durationMs = shallowRef(DEFAULT_ROUND_DURATION_MS);
  const activePlayerCount = shallowRef(0);
  const topPlayers = shallowRef<PlayerSummaryDto[]>([]);
  const finalStandings = shallowRef<PlayerSummaryDto[]>([]);
  const roomOptions = shallowRef<RoomOptionsDto | null>(null);
  const roundTheme = shallowRef<RoundThemeStateDto | null>(null);
  const reconnecting = shallowRef(false);

  const allowPlayerPass = computed(() => roomOptions.value?.pacing.allowPlayerPass ?? false);
  const hideLiveScoresUntilSummary = computed(
    () => roomOptions.value?.pacing.hideLiveScoresUntilSummary ?? false,
  );
  const showStageSolvers = computed(() => roomOptions.value?.pacing.showStageSolvers ?? true);

  const timeRemainingMs = computed(() => Math.max(0, durationMs.value - elapsedMs.value));
  const progressPercent = computed(() => {
    if (durationMs.value <= 0) {
      return 0;
    }
    return Math.min(100, Math.max(0, Math.round((elapsedMs.value / durationMs.value) * 100)));
  });

  const isSummaryStage = computed(
    () =>
      status.value === RoomStatusValues.SongSummary ||
      status.value === RoomStatusValues.RoundSummary,
  );

  const hasMoreSongsInRound = computed(
    () => songNumber.value > 0 && songNumber.value < effectiveSongsInRound.value,
  );

  const isFinalRound = computed(
    () =>
      gameRoundNumber.value >= totalRounds.value &&
      totalRounds.value > 0 &&
      !hasMoreSongsInRound.value,
  );

  function applyCommonSnapshot(
    snapshot: RoomSyncSnapshotDto,
    scoreboards?: LiveScoreboardTarget,
  ): void {
    roomCode.value = snapshot.roomCode;
    status.value = snapshot.status;
    roundNumber.value = snapshot.roundNumber;
    totalRounds.value = snapshot.totalRounds;
    gameRoundNumber.value = snapshot.gameRoundNumber ?? (snapshot.roundNumber || 0);
    songsPerRound.value = snapshot.songsPerRound ?? initialSongsPerRound;
    songNumber.value = snapshot.songNumber ?? (snapshot.roundNumber > 0 ? 1 : 0);
    effectiveSongsInRound.value = snapshot.effectiveSongsInRound ?? songsPerRound.value;
    roundPlaylistName.value = snapshot.roundPlaylistName ?? null;
    scoringMode.value = snapshot.scoringMode ?? ScoringModeValues.Absolute;
    currentRoundId.value = snapshot.currentRoundId;
    currentTitleMask.value = snapshot.currentTitleMask ?? '';
    currentArtistMask.value = snapshot.currentArtistMask ?? '';
    elapsedMs.value = snapshot.elapsedMs;
    durationMs.value = snapshot.durationMs || DEFAULT_ROUND_DURATION_MS;
    topPlayers.value = snapshot.topPlayers;
    if (snapshot.roomOptions) {
      roomOptions.value = snapshot.roomOptions;
    }
    roundTheme.value = snapshot.roundTheme ?? null;
    scoreboards?.applySummaryDetails(snapshot.summaryDetails);

    if (snapshot.status === RoomStatusValues.Finished) {
      finalStandings.value = snapshot.topPlayers;
    }
  }

  function applyRoundStarted(
    roundId: string,
    roundNum: number,
    total: number,
    initialTitleMask: string,
    initialArtistMask: string,
    roundDurationMs: number,
    scoreboards?: LiveScoreboardTarget,
  ): void {
    status.value = RoomStatusValues.Playing;
    currentRoundId.value = roundId;
    roundNumber.value = roundNum;
    totalRounds.value = total;
    currentTitleMask.value = initialTitleMask;
    currentArtistMask.value = initialArtistMask;
    elapsedMs.value = 0;
    durationMs.value = roundDurationMs || DEFAULT_ROUND_DURATION_MS;
    scoreboards?.clearScoreboards();
  }

  function applySongContextUpdated(context: SongContextDto): void {
    gameRoundNumber.value = context.gameRoundNumber;
    totalRounds.value = context.totalGameRounds;
    songNumber.value = context.songNumber;
    effectiveSongsInRound.value = context.effectiveSongsInRound;
    roundPlaylistName.value = context.roundPlaylistName;
    scoringMode.value = context.scoringMode;
  }

  function applyRevealCharacters(roundId: string, reveals: CharRevealDto[]): void {
    if (roundId !== currentRoundId.value) {
      return;
    }
    const updated = applyRevealsToDualMasks(
      currentTitleMask.value,
      currentArtistMask.value,
      reveals,
    );
    currentTitleMask.value = updated.titleMask;
    currentArtistMask.value = updated.artistMask;
  }

  function applyRoundPaused(roundId: string, pausedElapsedMs: number): boolean {
    if (currentRoundId.value && roundId !== currentRoundId.value) {
      return false;
    }
    status.value = RoomStatusValues.Paused;
    elapsedMs.value = pausedElapsedMs;
    return true;
  }

  function applyRoundResumed(roundId: string, resumedElapsedMs: number): boolean {
    if (currentRoundId.value && roundId !== currentRoundId.value) {
      return false;
    }
    status.value = RoomStatusValues.Playing;
    elapsedMs.value = resumedElapsedMs;
    return true;
  }

  function applyStageSummaryUpdated(
    summary: SummaryDetailsDto,
    scoreboards: LiveScoreboardTarget,
  ): void {
    status.value = summary.status;
    gameRoundNumber.value = summary.gameRoundNumber;
    totalRounds.value = summary.totalGameRounds;
    songNumber.value = summary.songNumber;
    effectiveSongsInRound.value = summary.effectiveSongsInRound;
    roundPlaylistName.value = summary.roundPlaylistName;
    scoringMode.value = summary.scoringMode;
    scoreboards.applySummaryDetails(summary);
    topPlayers.value = summary.secondaryTop;
    if (summary.status === RoomStatusValues.Finished) {
      finalStandings.value = summary.secondaryTop;
    }
  }

  function applyGameEnded(totalRoundsCount: number, finalLeaderboard: PlayerSummaryDto[]): void {
    status.value = RoomStatusValues.Finished;
    totalRounds.value = totalRoundsCount;
    finalStandings.value = finalLeaderboard;
    topPlayers.value = finalLeaderboard;
  }

  function applyRoomOptions(options: RoomOptionsDto): void {
    roomOptions.value = options;
  }

  function resetLiveState(): void {
    roomCode.value = null;
    status.value = RoomStatusValues.Lobby;
    roundNumber.value = 0;
    totalRounds.value = initialTotalRounds;
    gameRoundNumber.value = 0;
    songsPerRound.value = initialSongsPerRound;
    songNumber.value = 0;
    effectiveSongsInRound.value = initialSongsPerRound;
    roundPlaylistName.value = null;
    scoringMode.value = ScoringModeValues.Absolute;
    currentRoundId.value = null;
    currentTitleMask.value = '';
    currentArtistMask.value = '';
    elapsedMs.value = 0;
    durationMs.value = DEFAULT_ROUND_DURATION_MS;
    activePlayerCount.value = 0;
    topPlayers.value = [];
    finalStandings.value = [];
    roomOptions.value = null;
    roundTheme.value = null;
  }

  function applyRoundThemeUpdated(theme: RoundThemeStateDto | null): void {
    roundTheme.value = theme;
  }

  return {
    roomCode,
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
    roomOptions,
    roundTheme,
    allowPlayerPass,
    hideLiveScoresUntilSummary,
    showStageSolvers,
    reconnecting,
    timeRemainingMs,
    progressPercent,
    isSummaryStage,
    hasMoreSongsInRound,
    isFinalRound,
    applyCommonSnapshot,
    applyRoundStarted,
    applySongContextUpdated,
    applyRevealCharacters,
    applyRoundPaused,
    applyRoundResumed,
    applyStageSummaryUpdated,
    applyGameEnded,
    applyRoomOptions,
    applyRoundThemeUpdated,
    resetLiveState,
  };
}
