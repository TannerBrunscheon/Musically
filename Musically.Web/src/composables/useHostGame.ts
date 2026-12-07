import { computed, onScopeDispose, ref, shallowRef } from 'vue';
import type { RouteLocationNormalizedLoaded, Router } from 'vue-router';
import { useRoundElapsedTimer, useSummaryCountdown } from '@/composables/useGameTimers';
import { useHostAudio } from '@/composables/useHostAudio';
import { useHostModeration } from '@/composables/useHostModeration';
import { useHostQueue } from '@/composables/useHostQueue';
import { useLobbyRoster } from '@/composables/useLobbyRoster';
import { useScoreboards } from '@/composables/useScoreboards';
import { gameHubClient } from '@/services/gameHubClient';
import type { useAuthStore } from '@/stores/useAuthStore';
import {
  type HostActiveSongDto,
  type LiveSolveFeedEntry,
  type MusicProviderType,
  type PlayerSummaryDto,
  type RoomOptionsDto,
  type RoomRoundPlanDto,
  RoomStatus,
  type RoomSyncSnapshotDto,
  type RoundConfigInputDto,
  ScoringMode,
  type SongContextDto,
  type SummaryDetailsDto,
  type UpdateRoomOptionsInputDto,
} from '@/types/game';
import {
  applyRevealsToDualMasks,
  clampGameRounds,
  clampSongsPerRound,
  clampSummaryDurationMs,
  DEFAULT_GAME_ROUNDS,
  DEFAULT_ROUND_DURATION_MS,
  DEFAULT_SONGS_PER_ROUND,
  DEFAULT_SUMMARY_DURATION_MS,
} from '@/utils/maskUtils';
import {
  clampRevealIntervalMs,
  DEFAULT_REVEAL_INTERVAL_MS,
} from '@/utils/scoreboardReveal';
import {
  buildStageDisplayUrl,
  clearDisplayToken,
  clearHostToken,
  getDisplayToken,
  getHostToken,
  normalizeRoomCode,
  setDisplayToken,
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
}

/**
 * Coordinates active Host room state, SignalR subscriptions, and stage transitions,
 * delegating speaker audio, lobby pagination, timers, and dual scoreboards to focused capabilities.
 */
const MAX_LIVE_SOLVE_FEED_ENTRIES = 50;

export function useHostGame(
  route: RouteLocationNormalizedLoaded,
  router: Router,
  authStore: AuthStore,
) {
  const roomCode = ref<string | null>(null);
  const hostToken = ref<string | null>(null);
  const displayToken = shallowRef<string | null>(null);
  const status = ref<RoomStatus>(RoomStatus.Lobby);
  const roundNumber = ref(0);
  const totalRounds = ref(DEFAULT_GAME_ROUNDS);
  const gameRoundNumber = ref(0);
  const songsPerRound = ref(DEFAULT_SONGS_PER_ROUND);
  const songNumber = ref(0);
  const effectiveSongsInRound = ref(DEFAULT_SONGS_PER_ROUND);
  const roundPlaylistName = ref<string | null>(null);
  const scoringMode = ref<ScoringMode>(ScoringMode.Absolute);
  const roundPlans = ref<RoomRoundPlanDto[]>([]);
  const currentRoundId = ref<string | null>(null);
  const currentTitleMask = ref('');
  const currentArtistMask = ref('');
  const hostActiveSong = ref<HostActiveSongDto | null>(null);
  const liveSolveFeed = ref<LiveSolveFeedEntry[]>([]);
  const elapsedMs = ref(0);
  const durationMs = ref(DEFAULT_ROUND_DURATION_MS);
  const activePlayerCount = ref(0);
  const topPlayers = ref<PlayerSummaryDto[]>([]);
  const finalStandings = ref<PlayerSummaryDto[]>([]);
  const scoreboardRevealed = ref(false);

  const autoAdvanceEnabled = ref(false);
  const summaryDelaySeconds = ref(DEFAULT_SUMMARY_DURATION_MS / 1000);
  const endSongEarlyEnabled = ref(true);
  const scoreboardRevealIntervalMs = ref(DEFAULT_REVEAL_INTERVAL_MS);
  const copiedJoinLink = ref(false);
  const copiedStageLink = shallowRef(false);
  const busyAction = ref(false);
  const reconnecting = ref(false);
  const errorMessage = ref<string | null>(null);

  let solveEntrySeq = 0;

  let autoJoinAttemptedForParam: string | null = null;
  const unsubscribers: Array<() => void> = [];

  const isSummaryStage = computed(
    () => status.value === RoomStatus.SongSummary || status.value === RoomStatus.RoundSummary,
  );
  const summaryDurationMs = computed(() => clampSummaryDurationMs(summaryDelaySeconds.value * 1000));

  function requireHostToken(): string {
    if (hostToken.value) {
      return hostToken.value;
    }
    if (roomCode.value) {
      const stored = getHostToken(roomCode.value);
      if (stored) {
        hostToken.value = stored;
        return stored;
      }
    }
    throw new Error('Missing host token. Attempting recovery...');
  }

  const audio = useHostAudio({
    roomCode,
    status,
    currentRoundId,
    elapsedMs,
    requireHostToken,
    onError: (msg) => {
      errorMessage.value = msg;
    },
  });

  const lobby = useLobbyRoster(roomCode, status, activePlayerCount);
  const queueState = useHostQueue({
    roomCode,
    requireHostToken,
  });
  const moderationState = useHostModeration({
    roomCode,
    requireHostToken,
  });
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
  const { summaryRemainingMs, startSummaryCountdown, stopSummaryTimer } = useSummaryCountdown(
    isSummaryStage,
    autoAdvanceEnabled,
    summaryDurationMs,
  );

  const joinUrl = computed(() => {
    if (!roomCode.value) {
      return '';
    }
    const origin = typeof window !== 'undefined' ? window.location.origin : '';
    return `${origin}/play/${roomCode.value}`;
  });

  const stageUrl = computed(() => {
    if (!roomCode.value || !displayToken.value) {
      return '';
    }
    const origin = typeof window !== 'undefined' ? window.location.origin : '';
    return buildStageDisplayUrl(origin, roomCode.value, displayToken.value);
  });

  const timeRemainingMs = computed(() => Math.max(0, durationMs.value - elapsedMs.value));
  const progressPercent = computed(() => {
    if (durationMs.value <= 0) {
      return 0;
    }
    return Math.min(100, Math.max(0, Math.round((elapsedMs.value / durationMs.value) * 100)));
  });

  const currentRoundPlan = computed(
    () => roundPlans.value.find((p) => p.gameRoundNumber === (gameRoundNumber.value || 1)) ?? null,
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

  const statusBadge = computed(() => {
    switch (status.value) {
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

  function stopAllTimers(): void {
    audio.stopSyncInterval();
    stopUiTimer();
    stopSummaryTimer();
  }

  function applySnapshot(snapshot: RoomSyncSnapshotDto): void {
    if (roomCode.value !== snapshot.roomCode) {
      lobby.resetLobbyRoster();
    }

    roomCode.value = snapshot.roomCode;
    status.value = snapshot.status;
    roundNumber.value = snapshot.roundNumber;
    totalRounds.value = snapshot.totalRounds;
    gameRoundNumber.value = snapshot.gameRoundNumber ?? (snapshot.roundNumber || 0);
    songsPerRound.value = snapshot.songsPerRound ?? DEFAULT_SONGS_PER_ROUND;
    songNumber.value = snapshot.songNumber ?? (snapshot.roundNumber > 0 ? 1 : 0);
    effectiveSongsInRound.value = snapshot.effectiveSongsInRound ?? songsPerRound.value;
    roundPlaylistName.value = snapshot.roundPlaylistName ?? null;
    scoringMode.value = snapshot.scoringMode ?? ScoringMode.Absolute;
    if (snapshot.roundPlans) {
      roundPlans.value = snapshot.roundPlans;
    }
    scoreboards.applySummaryDetails(snapshot.summaryDetails);

    currentRoundId.value = snapshot.currentRoundId;
    currentTitleMask.value = snapshot.currentTitleMask ?? snapshot.currentMask ?? '';
    currentArtistMask.value = snapshot.currentArtistMask ?? '';
    hostActiveSong.value =
      snapshot.status === RoomStatus.Lobby || snapshot.status === RoomStatus.Finished
        ? null
        : (snapshot.hostActiveSong ?? hostActiveSong.value);
    elapsedMs.value = snapshot.elapsedMs;
    durationMs.value = snapshot.durationMs || DEFAULT_ROUND_DURATION_MS;
    topPlayers.value = snapshot.topPlayers;
    activePlayerCount.value = Math.max(activePlayerCount.value, snapshot.topPlayers.length);
    scoreboardRevealed.value = Boolean(snapshot.scoreboardRevealCompleted);
    if (snapshot.roomOptions) {
      applyRoomOptions(snapshot.roomOptions);
    }

    const cachedDisplayToken = getDisplayToken(snapshot.roomCode);
    if (cachedDisplayToken) {
      displayToken.value = cachedDisplayToken;
    }

    audio.syncFromSnapshot(snapshot);
    void audio.refreshOutputDevices();

    if (snapshot.status === RoomStatus.Playing) {
      startUiTimer();
    } else if (
      snapshot.status === RoomStatus.Paused ||
      snapshot.status === RoomStatus.Buffering
    ) {
      stopUiTimer();
      stopSummaryTimer();
    } else if (isSummaryStage.value) {
      stopUiTimer();
      if (scoreboardRevealed.value) {
        startSummaryCountdown(0);
      } else {
        stopSummaryTimer();
      }
      void scoreboards.fetchFullScoreboards();
    } else if (snapshot.status === RoomStatus.Finished) {
      stopUiTimer();
      stopSummaryTimer();
      finalStandings.value = snapshot.topPlayers;
      void scoreboards.fetchFullScoreboards();
    }
  }

  async function ensureDisplayToken(): Promise<string | null> {
    if (!roomCode.value) {
      return null;
    }
    if (displayToken.value) {
      return displayToken.value;
    }
    const cached = getDisplayToken(roomCode.value);
    if (cached) {
      displayToken.value = cached;
      return cached;
    }
    try {
      const result = await gameHubClient.getDisplayToken(roomCode.value, requireHostToken());
      displayToken.value = result.displayToken;
      setDisplayToken(result.roomCode, result.displayToken);
      return result.displayToken;
    } catch {
      return null;
    }
  }

  async function rejoinOrRecoverRoom(targetCode: string): Promise<void> {
    const normalized = normalizeRoomCode(targetCode);
    if (!normalized) {
      errorMessage.value = 'Enter a valid room code.';
      return;
    }

    busyAction.value = true;
    errorMessage.value = null;

    try {
      const existingToken = getHostToken(normalized);
      if (existingToken) {
        try {
          hostToken.value = existingToken;
          roomCode.value = normalized;
          await gameHubClient.joinRoomAsHost(normalized, existingToken);
          void ensureDisplayToken();
          void queueState.loadQueue();
          return;
        } catch {
          clearHostToken(normalized);
        }
      }

      const recovered = await gameHubClient.recoverHostToken(normalized);
      setHostToken(recovered.roomCode, recovered.hostToken);
      hostToken.value = recovered.hostToken;
      roomCode.value = recovered.roomCode;
      void ensureDisplayToken();
      void queueState.loadQueue();
      await router.replace({ name: 'host', params: { roomCode: recovered.roomCode } });
    } catch (err) {
      errorMessage.value = err instanceof Error ? err.message : 'Could not rejoin or recover room.';
      roomCode.value = null;
      hostToken.value = null;
    } finally {
      busyAction.value = false;
    }
  }

  async function createGameRoom(payload: CreateGameRoomPayload): Promise<void> {
    if (!authStore.isAuthenticated) {
      authStore.login(route.fullPath || '/host');
      return;
    }

    busyAction.value = true;
    errorMessage.value = null;

    try {
      const clampedRounds = clampGameRounds(payload.totalRounds);
      const clampedSongs = clampSongsPerRound(payload.songsPerRound);
      const clampedSummaryMs = clampSummaryDurationMs(payload.summaryDurationMs);
      const nextEndSongEarly = payload.endSongEarlyEnabled ?? true;
      const nextRevealIntervalMs = clampRevealIntervalMs(payload.scoreboardRevealIntervalMs);
      autoAdvanceEnabled.value = payload.autoAdvance;
      summaryDelaySeconds.value = Math.round(clampedSummaryMs / 1000);
      endSongEarlyEnabled.value = nextEndSongEarly;
      scoreboardRevealIntervalMs.value = nextRevealIntervalMs;

      const created = await gameHubClient.createGameRoom(
        payload.hostName,
        clampedRounds,
        clampedSongs,
        payload.providerType,
        payload.externalPlaylistId,
        payload.roundConfigs,
        payload.scoringMode,
      );

      setHostToken(created.roomCode, created.hostToken);
      roomCode.value = created.roomCode;
      hostToken.value = created.hostToken;
      if (created.displayToken) {
        displayToken.value = created.displayToken;
        setDisplayToken(created.roomCode, created.displayToken);
      } else {
        displayToken.value = null;
        void ensureDisplayToken();
      }
      status.value = RoomStatus.Lobby;
      roundNumber.value = 0;
      totalRounds.value = clampedRounds;
      gameRoundNumber.value = 0;
      songsPerRound.value = clampedSongs;
      songNumber.value = 0;
      effectiveSongsInRound.value = clampedSongs;
      scoringMode.value = payload.scoringMode;
      audio.playbackProvider.value = payload.providerType;
      hostActiveSong.value = null;
      liveSolveFeed.value = [];
      topPlayers.value = [];
      lobby.resetLobbyRoster();
      activePlayerCount.value = 0;
      scoreboards.clearScoreboards();
      queueState.resetQueue();
      moderationState.resetModeration();
      finalStandings.value = [];
      void audio.refreshOutputDevices();
      void queueState.loadQueue();

      if (
        payload.autoAdvance ||
        !nextEndSongEarly ||
        nextRevealIntervalMs !== DEFAULT_REVEAL_INTERVAL_MS
      ) {
        await gameHubClient.updateRoomOptions(created.roomCode, created.hostToken, {
          autoAdvanceEnabled: payload.autoAdvance,
          summaryDurationMs: clampedSummaryMs,
          endSongEarlyEnabled: nextEndSongEarly,
          scoreboardRevealIntervalMs: nextRevealIntervalMs,
        });
      }

      await router.replace({ name: 'host', params: { roomCode: created.roomCode } });
    } catch (err) {
      errorMessage.value = err instanceof Error ? err.message : 'Unable to create room.';
    } finally {
      busyAction.value = false;
    }
  }

  async function handleEnableAudioAndStart(): Promise<void> {
    if (!roomCode.value) {
      return;
    }
    busyAction.value = true;
    errorMessage.value = null;

    try {
      await audio.unlockFromGesture();
      await gameHubClient.startNextRound(roomCode.value, requireHostToken());
    } catch (err) {
      const message = err instanceof Error ? err.message : 'Failed to unlock audio or start round.';
      errorMessage.value = message;
      audio.audioErrorMessage.value = message;
    } finally {
      busyAction.value = false;
    }
  }

  async function handlePausePlayback(): Promise<void> {
    if (!roomCode.value || !currentRoundId.value || status.value !== RoomStatus.Playing) {
      return;
    }
    busyAction.value = true;
    errorMessage.value = null;
    try {
      await gameHubClient.pausePlayback(
        roomCode.value,
        requireHostToken(),
        currentRoundId.value,
      );
      audio.syncFromPauseEvent();
    } catch (err) {
      errorMessage.value = err instanceof Error ? err.message : 'Unable to pause playback.';
    } finally {
      busyAction.value = false;
    }
  }

  async function handleSkipCurrentSong(): Promise<void> {
    if (!roomCode.value || !currentRoundId.value) {
      return;
    }
    busyAction.value = true;
    errorMessage.value = null;
    try {
      await gameHubClient.skipCurrentSong(
        roomCode.value,
        requireHostToken(),
        currentRoundId.value,
      );
    } catch (err) {
      errorMessage.value = err instanceof Error ? err.message : 'Unable to skip current song.';
    } finally {
      busyAction.value = false;
    }
  }

  async function openStageDisplay(): Promise<void> {
    errorMessage.value = null;
    const token = await ensureDisplayToken();
    if (!token || !stageUrl.value) {
      errorMessage.value = 'Unable to resolve Stage Display link for this room.';
      return;
    }
    if (typeof window !== 'undefined') {
      window.open(stageUrl.value, '_blank', 'noopener');
    }
  }

  async function copyStageLink(): Promise<void> {
    const token = await ensureDisplayToken();
    if (!token || !stageUrl.value || !navigator.clipboard?.writeText) {
      errorMessage.value = 'Unable to copy Stage Display link automatically.';
      return;
    }
    try {
      await navigator.clipboard.writeText(stageUrl.value);
      copiedStageLink.value = true;
      setTimeout(() => {
        copiedStageLink.value = false;
      }, 2000);
    } catch {
      errorMessage.value = 'Unable to copy Stage Display link automatically.';
    }
  }

  async function handleRegenerateDisplayLink(): Promise<void> {
    if (!roomCode.value) {
      return;
    }
    busyAction.value = true;
    errorMessage.value = null;
    try {
      const result = await gameHubClient.regenerateDisplayToken(
        roomCode.value,
        requireHostToken(),
      );
      displayToken.value = result.displayToken;
      setDisplayToken(result.roomCode, result.displayToken);
    } catch (err) {
      errorMessage.value =
        err instanceof Error ? err.message : 'Unable to regenerate Stage Display link.';
    } finally {
      busyAction.value = false;
    }
  }

  async function handleResumeAudioClick(): Promise<void> {
    busyAction.value = true;
    errorMessage.value = null;
    try {
      await audio.resumePlayback(() => startUiTimer());
    } catch (err) {
      const message = err instanceof Error ? err.message : 'Unable to resume audio playback.';
      errorMessage.value = message;
      audio.audioErrorMessage.value = message;
    } finally {
      busyAction.value = false;
    }
  }

  function applyRoomOptions(options: RoomOptionsDto): void {
    scoringMode.value = options.scoringMode;
    endSongEarlyEnabled.value = options.endSongEarlyEnabled;
    autoAdvanceEnabled.value = options.autoAdvanceEnabled;
    summaryDelaySeconds.value = Math.round(clampSummaryDurationMs(options.summaryDurationMs) / 1000);
    scoreboardRevealIntervalMs.value = clampRevealIntervalMs(options.scoreboardRevealIntervalMs);
  }

  async function handleUpdateRoomOptions(patch: UpdateRoomOptionsInputDto): Promise<boolean> {
    if (!roomCode.value) {
      return false;
    }
    errorMessage.value = null;
    try {
      const updated = await gameHubClient.updateRoomOptions(
        roomCode.value,
        requireHostToken(),
        patch,
      );
      applyRoomOptions(updated);
      if (isSummaryStage.value) {
        if (!updated.autoAdvanceEnabled) {
          stopSummaryTimer();
        } else if (scoreboardRevealed.value) {
          startSummaryCountdown(0);
        }
      }
      return true;
    } catch (err) {
      errorMessage.value = err instanceof Error ? err.message : 'Failed to update room options.';
      return false;
    }
  }

  async function handleAutoAdvanceChange(): Promise<void> {
    if (!roomCode.value) {
      return;
    }
    const clampedMs = summaryDurationMs.value;
    summaryDelaySeconds.value = Math.round(clampedMs / 1000);
    await handleUpdateRoomOptions({
      autoAdvanceEnabled: autoAdvanceEnabled.value,
      summaryDurationMs: clampedMs,
    });
  }

  async function advanceSummaryStage(isSongAdvance: boolean): Promise<void> {
    if (!roomCode.value) {
      return;
    }
    busyAction.value = true;
    errorMessage.value = null;
    stopSummaryTimer();

    try {
      await audio.fadeOutForNextStep();
      if (!isSummaryStage.value) {
        return;
      }
      if (isSongAdvance) {
        await gameHubClient.startNextSong(roomCode.value, requireHostToken());
      } else {
        await gameHubClient.startNextRound(roomCode.value, requireHostToken());
      }
    } catch (err) {
      errorMessage.value = err instanceof Error ? err.message : 'Failed to start next track.';
    } finally {
      busyAction.value = false;
    }
  }

  async function handleFinishGame(): Promise<void> {
    if (!roomCode.value) {
      return;
    }
    busyAction.value = true;
    errorMessage.value = null;
    stopSummaryTimer();

    try {
      await audio.fadeOutForNextStep();
      if (!isSummaryStage.value) {
        return;
      }
      await gameHubClient.finishGame(roomCode.value, requireHostToken());
    } catch (err) {
      errorMessage.value = err instanceof Error ? err.message : 'Failed to finish game.';
    } finally {
      busyAction.value = false;
    }
  }

  function applyScoreboardRevealedLocally(): void {
    const wasRevealed = scoreboardRevealed.value;
    scoreboardRevealed.value = true;
    if (!wasRevealed && isSummaryStage.value && autoAdvanceEnabled.value) {
      startSummaryCountdown(0);
    }
  }

  async function handleRevealScoreboard(): Promise<void> {
    if (!roomCode.value || (!isSummaryStage.value && status.value !== RoomStatus.Finished)) {
      return;
    }
    busyAction.value = true;
    errorMessage.value = null;
    try {
      await gameHubClient.completeScoreboardReveal(roomCode.value, requireHostToken());
      applyScoreboardRevealedLocally();
    } catch (err) {
      errorMessage.value =
        err instanceof Error ? err.message : 'Failed to reveal Stage scoreboard.';
    } finally {
      busyAction.value = false;
    }
  }

  async function copyJoinLink(): Promise<void> {
    if (!joinUrl.value || !navigator.clipboard?.writeText) {
      return;
    }
    try {
      await navigator.clipboard.writeText(joinUrl.value);
      copiedJoinLink.value = true;
      setTimeout(() => {
        copiedJoinLink.value = false;
      }, 2000);
    } catch {
      errorMessage.value = 'Unable to copy link automatically. Share the room code directly.';
    }
  }

  function handlePlayAgain(): void {
    stopAllTimers();
    audio.resetAudio();

    if (roomCode.value) {
      clearHostToken(roomCode.value);
      clearDisplayToken(roomCode.value);
    }

    roomCode.value = null;
    hostToken.value = null;
    displayToken.value = null;
    status.value = RoomStatus.Lobby;
    roundNumber.value = 0;
    gameRoundNumber.value = 0;
    songNumber.value = 0;
    roundPlans.value = [];
    currentRoundId.value = null;
    currentTitleMask.value = '';
    currentArtistMask.value = '';
    hostActiveSong.value = null;
    liveSolveFeed.value = [];
    elapsedMs.value = 0;
    topPlayers.value = [];
    lobby.resetLobbyRoster();
    queueState.resetQueue();
    moderationState.resetModeration();
    activePlayerCount.value = 0;
    scoreboards.clearScoreboards();
    finalStandings.value = [];
    errorMessage.value = null;
    autoJoinAttemptedForParam = null;

    void router.replace({ name: 'host' });
  }

  function registerHubListeners(): void {
    unsubscribers.push(
      gameHubClient.setHandlers({
        FullStateSync: (snapshot) => {
          applySnapshot(snapshot);
          if (snapshot.status === RoomStatus.Lobby) {
            void lobby.loadLobbyPlayersPage(lobby.lobbyPage.value);
          }
        },
        RoomRosterUpdated: (count, players) => {
          activePlayerCount.value = count;
          topPlayers.value = players;
          if (status.value === RoomStatus.Lobby) {
            void lobby.loadLobbyPlayersPage(lobby.lobbyPage.value);
          }
        },
        HostSongMetadataUpdated: (song) => {
          if (hostActiveSong.value?.roundId !== song.roundId) {
            liveSolveFeed.value = [];
          }
          hostActiveSong.value = song;
        },
        RoomQueueUpdated: (nextQueue) => {
          queueState.applyQueueUpdate(nextQueue);
        },
        PlayerSolvedNotification: (
          playerId,
          displayName,
          target,
          pointsAwarded,
          totalScore,
          solveTimeMs,
          fullySolved,
        ) => {
          const entry: LiveSolveFeedEntry = {
            id: `${playerId}-${target}-${++solveEntrySeq}`,
            playerId,
            displayName,
            target,
            pointsAwarded,
            totalScore,
            solveTimeMs,
            fullySolved,
          };
          liveSolveFeed.value = [entry, ...liveSolveFeed.value].slice(0, MAX_LIVE_SOLVE_FEED_ENTRIES);
        },
        LoadTrack: (roundId, providerType, uri, offsetMs, trackDurationMs) => {
          stopAllTimers();
          status.value = RoomStatus.Buffering;
          scoreboardRevealed.value = false;
          currentRoundId.value = roundId;
          durationMs.value = trackDurationMs || DEFAULT_ROUND_DURATION_MS;
          liveSolveFeed.value = [];
          scoreboards.clearScoreboards();
          audio.loadAndPlayTrack(roundId, providerType, uri, offsetMs);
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
          scoreboardRevealed.value = false;
          currentRoundId.value = roundId;
          roundNumber.value = roundNum;
          totalRounds.value = total;
          currentTitleMask.value = initialTitleMask;
          currentArtistMask.value = initialArtistMask;
          elapsedMs.value = 0;
          durationMs.value = roundDurationMs || DEFAULT_ROUND_DURATION_MS;
          scoreboards.clearScoreboards();
          audio.needsAudioResume.value = false;
          startUiTimer();
          audio.startSyncInterval();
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
            audio.syncFromPauseEvent();
          }
        },
        RoundResumed: (roundId, resumedElapsedMs) => {
          if (!currentRoundId.value || roundId === currentRoundId.value) {
            status.value = RoomStatus.Playing;
            elapsedMs.value = resumedElapsedMs;
            audio.needsAudioResume.value = false;
            audio.audioStatus.value = 'playing';
            startUiTimer();
            audio.startSyncInterval();
          }
        },
        RoundEnded: (roundId, title, artist, albumArtUrl, leaderboard) => {
          audio.stopSyncInterval();
          stopUiTimer();
          if (status.value !== RoomStatus.Finished && status.value !== RoomStatus.SongSummary) {
            status.value = RoomStatus.RoundSummary;
            scoreboardRevealed.value = false;
          }
          scoreboards.roundSummary.value = { roundId, title, artist, albumArtUrl, leaderboard };
          topPlayers.value = leaderboard;
          audio.needsAudioResume.value = false;
          if (scoreboardRevealed.value && autoAdvanceEnabled.value) {
            startSummaryCountdown(0);
          } else {
            stopSummaryTimer();
          }
        },
        StageSummaryUpdated: (summary: SummaryDetailsDto) => {
          audio.stopSyncInterval();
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
          audio.needsAudioResume.value = false;
          if (summary.status === RoomStatus.Finished) {
            stopSummaryTimer();
            finalStandings.value = summary.secondaryTop;
            audio.fadeOutOnGameEnd();
          } else if (scoreboardRevealed.value && autoAdvanceEnabled.value) {
            startSummaryCountdown(0);
          } else {
            stopSummaryTimer();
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
          if (isSummaryStage.value || status.value === RoomStatus.Finished) {
            void scoreboards.fetchFullScoreboards();
          }
        },
        ScoreboardRevealCompleted: () => {
          applyScoreboardRevealedLocally();
        },
        RoomOptionsUpdated: (options: RoomOptionsDto) => {
          applyRoomOptions(options);
        },
        GameEnded: (totalRoundsCount, finalLeaderboard) => {
          stopAllTimers();
          if (status.value !== RoomStatus.Finished) {
            scoreboardRevealed.value = false;
          }
          status.value = RoomStatus.Finished;
          totalRounds.value = totalRoundsCount;
          finalStandings.value = finalLeaderboard;
          topPlayers.value = finalLeaderboard;
          audio.needsAudioResume.value = false;
          void scoreboards.fetchFullScoreboards();
          audio.fadeOutOnGameEnd();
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
        if (roomCode.value) {
          await rejoinOrRecoverRoom(roomCode.value);
        }
      }),
    );
  }

  async function maybeRecoverRouteRoom(): Promise<void> {
    if (!authStore.initialized || !authStore.isAuthenticated) {
      return;
    }
    const rawParam = typeof route.params.roomCode === 'string' ? route.params.roomCode : '';
    const paramCode = normalizeRoomCode(rawParam);
    if (paramCode && paramCode !== roomCode.value && autoJoinAttemptedForParam !== paramCode) {
      autoJoinAttemptedForParam = paramCode;
      await rejoinOrRecoverRoom(paramCode);
    }
  }

  onScopeDispose(() => {
    stopAllTimers();
    for (const unsubscribe of unsubscribers) {
      unsubscribe();
    }
    unsubscribers.length = 0;
  });

  return {
    roomCode,
    displayToken,
    stageUrl,
    status,
    roundNumber,
    totalRounds,
    gameRoundNumber,
    songsPerRound,
    songNumber,
    effectiveSongsInRound,
    roundPlaylistName,
    scoringMode,
    roundPlans,
    currentRoundId,
    currentTitleMask,
    currentArtistMask,
    hostActiveSong,
    liveSolveFeed,
    elapsedMs,
    durationMs,
    activePlayerCount,
    topPlayers,
    finalStandings,
    scoreboardRevealed,
    autoAdvanceEnabled,
    summaryDelaySeconds,
    endSongEarlyEnabled,
    scoreboardRevealIntervalMs,
    copiedJoinLink,
    copiedStageLink,
    busyAction,
    reconnecting,
    errorMessage,
    summaryRemainingMs,
    joinUrl,
    timeRemainingMs,
    progressPercent,
    currentRoundPlan,
    hasMoreSongsInRound,
    isFinalRound,
    statusBadge,
    ...audio,
    ...lobby,
    ...queueState,
    ...moderationState,
    ...scoreboards,
    registerHubListeners,
    createGameRoom,
    rejoinOrRecoverRoom,
    handleEnableAudioAndStart,
    handlePausePlayback,
    handleSkipCurrentSong,
    handleResumeAudioClick,
    handleAutoAdvanceChange,
    handleUpdateRoomOptions,
    handleNextSong: () => advanceSummaryStage(true),
    handleNextRound: () => advanceSummaryStage(false),
    handleFinishGame,
    handleRevealScoreboard,
    openStageDisplay,
    copyStageLink,
    handleRegenerateDisplayLink,
    copyJoinLink,
    handlePlayAgain,
    maybeRecoverRouteRoom,
  };
}
