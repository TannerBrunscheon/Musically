import { computed, ref } from 'vue';
import type { RouteLocationNormalizedLoaded, Router } from 'vue-router';
import QRCode from 'qrcode';
import { createHostAudioPlayer, type IHostAudioPlayer } from '@/audio/HostAudioPlayer';
import { useRoundElapsedTimer, useSummaryCountdown } from '@/composables/useGameTimers';
import { useSpotifySetup } from '@/composables/useSpotifySetup';
import { gameHubClient } from '@/services/gameHubClient';
import type { useAuthStore } from '@/stores/useAuthStore';
import {
  type HostAudioStatus,
  type MusicProviderType,
  type PlayerSummaryDto,
  type RoomRoundPlanDto,
  type RoomScoreboardsDto,
  RoomStatus,
  type RoomSyncSnapshotDto,
  type RoundConfigInputDto,
  type RoundSummaryInfo,
  ScoringMode,
  type SongContextDto,
  type SummaryDetailsDto,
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
  clearHostToken,
  getHostToken,
  normalizeRoomCode,
  setHostToken,
} from '@/utils/sessionStorage';

type AuthStore = ReturnType<typeof useAuthStore>;

const SYNC_INTERVAL_MS = 2000;
const SUMMARY_FADE_OUT_MS = 700;
const GAME_END_FADE_OUT_MS = 600;
export const LOBBY_PAGE_SIZE = 10;

export interface PerRoundSourceConfig {
  providerType: MusicProviderType;
  externalPlaylistId: string;
}

export function useHostRoom(
  route: RouteLocationNormalizedLoaded,
  router: Router,
  authStore: AuthStore,
) {
  // Setup / Rejoin form state
  const hostDisplayName = ref('Host');
  const totalRoundsInput = ref(DEFAULT_GAME_ROUNDS);
  const songsPerRoundInput = ref(DEFAULT_SONGS_PER_ROUND);
  const scoringModeInput = ref<ScoringMode>(ScoringMode.Absolute);
  const providerTypeInput = ref<MusicProviderType>('local');
  const customizePerRound = ref(false);
  const perRoundOverrides = ref<Record<number, PerRoundSourceConfig>>({});
  const autoAdvanceEnabled = ref(false);
  const summaryDelaySeconds = ref(DEFAULT_SUMMARY_DURATION_MS / 1000);
  const rejoinCodeInput = ref('');

  // Active room state
  const roomCode = ref<string | null>(null);
  const hostToken = ref<string | null>(null);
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
  const elapsedMs = ref(0);
  const durationMs = ref(DEFAULT_ROUND_DURATION_MS);
  const activePlayerCount = ref(0);
  const topPlayers = ref<PlayerSummaryDto[]>([]);
  const lobbyPlayersPage = ref<PlayerSummaryDto[]>([]);
  const lobbyPage = ref(1);
  const lobbyTotalPages = ref(1);
  const lobbyPlayersLoaded = ref(false);
  const roundSummary = ref<RoundSummaryInfo | null>(null);
  const stageSummary = ref<SummaryDetailsDto | null>(null);
  const fullScoreboards = ref<RoomScoreboardsDto | null>(null);
  const finalStandings = ref<PlayerSummaryDto[]>([]);

  // Audio & UI state
  const playbackProvider = ref<MusicProviderType>('local');
  const playbackUri = ref<string | null>(null);
  const startOffsetMs = ref(0);
  const hostLastKnownAudioOffsetMs = ref<number | null>(null);
  const audioUnlocked = ref(false);
  const audioStatus = ref<HostAudioStatus>('idle');
  const needsAudioResume = ref(false);
  const qrCodeDataUrl = ref<string | null>(null);
  const copiedJoinLink = ref(false);
  const busyAction = ref(false);
  const reconnecting = ref(false);
  const errorMessage = ref<string | null>(null);
  const audioErrorMessage = ref<string | null>(null);

  let audioPlayer: IHostAudioPlayer | null = null;
  let audioPlayerProvider: MusicProviderType | null = null;
  let confirmedRoundId: string | null = null;
  let syncTimerId: ReturnType<typeof setInterval> | null = null;
  let autoJoinAttemptedForParam: string | null = null;
  let lobbyPageRequestSeq = 0;
  const unsubscribers: Array<() => void> = [];

  const isSummaryStage = computed(
    () => status.value === RoomStatus.SongSummary || status.value === RoomStatus.RoundSummary,
  );
  const summaryDurationMs = computed(() => clampSummaryDurationMs(summaryDelaySeconds.value * 1000));
  const spotify = useSpotifySetup(route, authStore, providerTypeInput, () => {
    errorMessage.value = null;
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

  const spotifySelectionMissing = computed(
    () =>
      providerTypeInput.value === 'spotify' &&
      (!spotify.spotifyConnected.value || !spotify.selectedSpotifyPlaylistId.value),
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

  function getOrCreateAudioPlayer(provider: MusicProviderType = 'local'): IHostAudioPlayer {
    if (audioPlayer && audioPlayerProvider === provider) {
      return audioPlayer;
    }
    audioPlayer?.dispose();
    audioPlayer = createHostAudioPlayer(provider);
    audioPlayerProvider = provider;
    return audioPlayer;
  }

  function stopSyncInterval(): void {
    if (syncTimerId !== null) {
      clearInterval(syncTimerId);
      syncTimerId = null;
    }
  }

  function stopAllTimers(): void {
    stopSyncInterval();
    stopUiTimer();
    stopSummaryTimer();
  }

  function startSyncInterval(): void {
    stopSyncInterval();
    syncTimerId = setInterval(() => {
      if (
        status.value !== RoomStatus.Playing ||
        !roomCode.value ||
        !currentRoundId.value ||
        !audioPlayer
      ) {
        return;
      }
      let token: string;
      try {
        token = requireHostToken();
      } catch {
        return;
      }
      const currentOffsetMs = audioPlayer.getCurrentElapsedMs();
      hostLastKnownAudioOffsetMs.value = currentOffsetMs;
      void gameHubClient
        .syncPlaybackTime(roomCode.value, token, currentRoundId.value, currentOffsetMs)
        .catch((err) => {
          console.warn('SyncPlaybackTime failed:', err);
        });
    }, SYNC_INTERVAL_MS);
  }

  async function fetchFullScoreboards(): Promise<void> {
    if (!roomCode.value) {
      return;
    }
    try {
      fullScoreboards.value = await gameHubClient.getRoomScoreboards(roomCode.value);
    } catch {
      // Keep broadcast preview fallback if RPC fails transiently.
    }
  }

  async function handleScoreboardRevealComplete(): Promise<void> {
    if (!roomCode.value || !autoAdvanceEnabled.value || !isSummaryStage.value) {
      return;
    }
    try {
      await gameHubClient.completeScoreboardReveal(roomCode.value, requireHostToken());
    } catch {
      // Ignore reveal races during manual transitions.
    }
  }

  async function generateQrCode(): Promise<void> {
    if (!joinUrl.value) {
      qrCodeDataUrl.value = null;
      return;
    }
    try {
      qrCodeDataUrl.value = await QRCode.toDataURL(joinUrl.value, {
        width: 220,
        margin: 2,
        color: { dark: '#0c0e17', light: '#ffffff' },
      });
    } catch (err) {
      console.warn('QR generation failed:', err);
      qrCodeDataUrl.value = null;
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

  async function handleTrackPlaying(roundId: string): Promise<void> {
    if (confirmedRoundId === roundId || !roomCode.value) {
      return;
    }
    confirmedRoundId = roundId;
    audioUnlocked.value = true;
    audioStatus.value = 'playing';
    needsAudioResume.value = false;
    audioErrorMessage.value = null;
    try {
      await gameHubClient.confirmPlaybackStarted(roomCode.value, requireHostToken(), roundId);
    } catch (err) {
      confirmedRoundId = null;
      errorMessage.value = err instanceof Error ? err.message : 'Failed to confirm playback start.';
    }
  }

  function handleAudioError(err: Error): void {
    audioStatus.value = 'error';
    audioErrorMessage.value = err.message;
    needsAudioResume.value = true;
  }

  function fadeAndStopAudioOnGameEnd(): void {
    if (audioPlayer) {
      audioStatus.value = 'fading';
      void audioPlayer.fadeOutToStop(GAME_END_FADE_OUT_MS).finally(() => {
        audioStatus.value = 'stopped';
      });
    } else {
      audioStatus.value = 'stopped';
    }
  }

  function applySnapshot(snapshot: RoomSyncSnapshotDto): void {
    const roomChanged = roomCode.value !== snapshot.roomCode;
    if (roomChanged) {
      lobbyPage.value = 1;
      lobbyTotalPages.value = 1;
      lobbyPlayersPage.value = [];
      lobbyPlayersLoaded.value = false;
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

    currentRoundId.value = snapshot.currentRoundId;
    currentTitleMask.value = snapshot.currentTitleMask ?? snapshot.currentMask ?? '';
    currentArtistMask.value = snapshot.currentArtistMask ?? '';
    elapsedMs.value = snapshot.elapsedMs;
    durationMs.value = snapshot.durationMs || DEFAULT_ROUND_DURATION_MS;
    topPlayers.value = snapshot.topPlayers;
    activePlayerCount.value = Math.max(activePlayerCount.value, snapshot.topPlayers.length);

    if (snapshot.hostPlaybackProvider) {
      playbackProvider.value = snapshot.hostPlaybackProvider;
    }
    playbackUri.value = snapshot.hostPlaybackUri;
    startOffsetMs.value = snapshot.hostStartOffsetMs ?? 0;
    hostLastKnownAudioOffsetMs.value = snapshot.hostLastKnownAudioOffsetMs;

    void generateQrCode();

    if (snapshot.status === RoomStatus.Playing) {
      startUiTimer();
      if (audioUnlocked.value && audioStatus.value === 'playing') {
        needsAudioResume.value = false;
        startSyncInterval();
      } else {
        needsAudioResume.value = true;
        audioStatus.value = 'unlock-required';
      }
    } else if (snapshot.status === RoomStatus.Paused) {
      stopAllTimers();
      audioStatus.value = 'paused';
      needsAudioResume.value = true;
      void audioPlayer?.fadeOutToStop(0);
    } else if (snapshot.status === RoomStatus.Buffering) {
      stopAllTimers();
      if (!audioUnlocked.value || audioStatus.value !== 'playing') {
        needsAudioResume.value = true;
        audioStatus.value = 'unlock-required';
      }
    } else if (snapshot.status === RoomStatus.SongSummary || snapshot.status === RoomStatus.RoundSummary) {
      stopSyncInterval();
      stopUiTimer();
      needsAudioResume.value = false;
      void fetchFullScoreboards();
    } else if (snapshot.status === RoomStatus.Finished) {
      stopAllTimers();
      finalStandings.value = snapshot.topPlayers;
      needsAudioResume.value = false;
      void fetchFullScoreboards();
      fadeAndStopAudioOnGameEnd();
    }
  }

  async function loadLobbyPlayersPage(requestedPage = lobbyPage.value): Promise<void> {
    if (!roomCode.value || status.value !== RoomStatus.Lobby) {
      return;
    }

    const targetPage = Math.max(1, requestedPage);
    lobbyPage.value = targetPage;
    const seq = ++lobbyPageRequestSeq;

    try {
      const pageResult = await gameHubClient.getRoomPlayersPage(
        roomCode.value,
        targetPage,
        LOBBY_PAGE_SIZE,
      );
      if (seq !== lobbyPageRequestSeq || status.value !== RoomStatus.Lobby || !roomCode.value) {
        return;
      }
      lobbyPlayersPage.value = pageResult.players;
      lobbyPage.value = pageResult.page;
      lobbyTotalPages.value = pageResult.totalPages;
      lobbyPlayersLoaded.value = true;
      activePlayerCount.value = pageResult.totalCount;
    } catch {
      // Fall back to snapshot roster while reconnecting.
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
          return;
        } catch {
          clearHostToken(normalized);
        }
      }

      const recovered = await gameHubClient.recoverHostToken(normalized);
      setHostToken(recovered.roomCode, recovered.hostToken);
      hostToken.value = recovered.hostToken;
      roomCode.value = recovered.roomCode;
      await router.replace({ name: 'host', params: { roomCode: recovered.roomCode } });
    } catch (err) {
      errorMessage.value = err instanceof Error ? err.message : 'Could not rejoin or recover room.';
      roomCode.value = null;
      hostToken.value = null;
    } finally {
      busyAction.value = false;
    }
  }

  function registerHubListeners(): void {
    unsubscribers.push(
      gameHubClient.setHandlers({
        FullStateSync: (snapshot) => {
          applySnapshot(snapshot);
          if (snapshot.status === RoomStatus.Lobby) {
            void loadLobbyPlayersPage(lobbyPage.value);
          }
        },
        RoomRosterUpdated: (count, players) => {
          activePlayerCount.value = count;
          topPlayers.value = players;
          if (status.value === RoomStatus.Lobby) {
            void loadLobbyPlayersPage(lobbyPage.value);
          }
        },
        LoadTrack: (roundId, providerType, uri, offsetMs, trackDurationMs) => {
          stopSyncInterval();
          stopUiTimer();
          stopSummaryTimer();

          status.value = RoomStatus.Buffering;
          currentRoundId.value = roundId;
          playbackProvider.value = providerType;
          playbackUri.value = uri;
          startOffsetMs.value = offsetMs;
          durationMs.value = trackDurationMs || DEFAULT_ROUND_DURATION_MS;
          hostLastKnownAudioOffsetMs.value = 0;
          roundSummary.value = null;
          stageSummary.value = null;
          fullScoreboards.value = null;
          confirmedRoundId = null;
          audioErrorMessage.value = null;
          audioStatus.value = 'loading';

          const player = getOrCreateAudioPlayer(providerType);
          void player
            .loadAndPlay(uri, offsetMs, {
              onPlaying: () => void handleTrackPlaying(roundId),
              onError: handleAudioError,
            })
            .catch((err) => {
              handleAudioError(
                err instanceof Error ? err : new Error('Audio playback requires user click.'),
              );
            });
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
          roundSummary.value = null;
          stageSummary.value = null;
          fullScoreboards.value = null;
          needsAudioResume.value = false;

          startUiTimer();
          startSyncInterval();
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
            stopSyncInterval();
            stopUiTimer();
            audioStatus.value = 'paused';
            needsAudioResume.value = true;
            void audioPlayer?.fadeOutToStop(0);
          }
        },
        RoundResumed: (roundId, resumedElapsedMs) => {
          if (!currentRoundId.value || roundId === currentRoundId.value) {
            status.value = RoomStatus.Playing;
            elapsedMs.value = resumedElapsedMs;
            needsAudioResume.value = false;
            audioStatus.value = 'playing';
            startUiTimer();
            startSyncInterval();
          }
        },
        RoundEnded: (roundId, title, artist, albumArtUrl, leaderboard) => {
          stopSyncInterval();
          stopUiTimer();
          if (status.value !== RoomStatus.Finished && status.value !== RoomStatus.SongSummary) {
            status.value = RoomStatus.RoundSummary;
          }
          roundSummary.value = { roundId, title, artist, albumArtUrl, leaderboard };
          topPlayers.value = leaderboard;
          needsAudioResume.value = false;
          startSummaryCountdown();
        },
        StageSummaryUpdated: (summary: SummaryDetailsDto) => {
          stopSyncInterval();
          stopUiTimer();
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
          needsAudioResume.value = false;
          if (summary.status === RoomStatus.Finished) {
            stopSummaryTimer();
            finalStandings.value = summary.secondaryTop;
            fadeAndStopAudioOnGameEnd();
          } else {
            startSummaryCountdown();
          }
          void fetchFullScoreboards();
        },
        GameEnded: (totalRoundsCount, finalLeaderboard) => {
          stopAllTimers();
          status.value = RoomStatus.Finished;
          totalRounds.value = totalRoundsCount;
          finalStandings.value = finalLeaderboard;
          topPlayers.value = finalLeaderboard;
          needsAudioResume.value = false;
          void fetchFullScoreboards();
          fadeAndStopAudioOnGameEnd();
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

  async function handleCreateRoom(): Promise<void> {
    if (!authStore.isAuthenticated) {
      authStore.login(route.fullPath || '/host');
      return;
    }

    if (providerTypeInput.value === 'spotify') {
      if (!spotify.spotifyConnected.value) {
        errorMessage.value = 'Connect your Spotify Premium account before creating a Spotify room.';
        return;
      }
      if (!spotify.selectedSpotifyPlaylistId.value) {
        errorMessage.value = 'Select a Spotify playlist before creating a room.';
        return;
      }
    }

    busyAction.value = true;
    errorMessage.value = null;

    try {
      const clampedRounds = clampGameRounds(totalRoundsInput.value);
      const clampedSongs = clampSongsPerRound(songsPerRoundInput.value);
      totalRoundsInput.value = clampedRounds;
      songsPerRoundInput.value = clampedSongs;
      const hostName = hostDisplayName.value.trim() || authStore.displayName || 'Host';
      const externalPlaylistId =
        providerTypeInput.value === 'spotify' ? spotify.selectedSpotifyPlaylistId.value : null;

      const roundConfigs: RoundConfigInputDto[] | null = customizePerRound.value
        ? Array.from({ length: clampedRounds }, (_, idx) => {
            const roundIdx = idx + 1;
            const override = perRoundOverrides.value[roundIdx];
            const pType = override?.providerType ?? providerTypeInput.value;
            const pId =
              pType === 'spotify'
                ? override?.externalPlaylistId || spotify.selectedSpotifyPlaylistId.value || null
                : null;
            const pName =
              pType === 'spotify'
                ? (spotify.spotifyPlaylists.value.find((pl) => pl.id === pId)?.name ?? null)
                : 'Built-in Demo Pack';
            return {
              roundNumber: roundIdx,
              providerType: pType,
              externalPlaylistId: pId,
              playlistName: pName,
              songsPerRound: clampedSongs,
            };
          })
        : null;

      const created = await gameHubClient.createGameRoom(
        hostName,
        clampedRounds,
        clampedSongs,
        providerTypeInput.value,
        externalPlaylistId,
        roundConfigs,
        scoringModeInput.value,
      );

      setHostToken(created.roomCode, created.hostToken);
      roomCode.value = created.roomCode;
      hostToken.value = created.hostToken;
      status.value = RoomStatus.Lobby;
      roundNumber.value = 0;
      totalRounds.value = clampedRounds;
      gameRoundNumber.value = 0;
      songsPerRound.value = clampedSongs;
      songNumber.value = 0;
      effectiveSongsInRound.value = clampedSongs;
      scoringMode.value = scoringModeInput.value;
      playbackProvider.value = providerTypeInput.value;
      topPlayers.value = [];
      lobbyPlayersPage.value = [];
      lobbyPage.value = 1;
      lobbyTotalPages.value = 1;
      lobbyPlayersLoaded.value = false;
      activePlayerCount.value = 0;
      roundSummary.value = null;
      stageSummary.value = null;
      fullScoreboards.value = null;
      finalStandings.value = [];

      if (autoAdvanceEnabled.value) {
        await gameHubClient.setAutoAdvance(
          created.roomCode,
          created.hostToken,
          true,
          summaryDurationMs.value,
        );
      }

      await router.replace({ name: 'host', params: { roomCode: created.roomCode } });
      await generateQrCode();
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
    audioErrorMessage.value = null;

    try {
      const player = getOrCreateAudioPlayer(playbackProvider.value);
      await player.unlockFromGesture();
      audioUnlocked.value = true;
      await gameHubClient.startNextRound(roomCode.value, requireHostToken());
    } catch (err) {
      const message = err instanceof Error ? err.message : 'Failed to unlock audio or start round.';
      errorMessage.value = message;
      audioErrorMessage.value = message;
    } finally {
      busyAction.value = false;
    }
  }

  async function handleResumeAudioClick(): Promise<void> {
    if (!roomCode.value || !currentRoundId.value || !playbackUri.value) {
      return;
    }

    busyAction.value = true;
    errorMessage.value = null;
    audioErrorMessage.value = null;

    try {
      const roundId = currentRoundId.value;
      const token = requireHostToken();
      const player = getOrCreateAudioPlayer(playbackProvider.value);
      await player.unlockFromGesture();
      audioUnlocked.value = true;

      if (status.value === RoomStatus.Buffering) {
        await player.loadAndPlay(playbackUri.value, startOffsetMs.value, {
          onPlaying: () => void handleTrackPlaying(roundId),
          onError: handleAudioError,
        });
        return;
      }

      const offsetToSeek = hostLastKnownAudioOffsetMs.value ?? elapsedMs.value;
      await player.seekAndResume(
        playbackUri.value,
        offsetToSeek,
        {
          onPlaying: () => {
            audioStatus.value = 'playing';
            needsAudioResume.value = false;
            if (status.value === RoomStatus.Paused) {
              void gameHubClient
                .resumePlayback(roomCode.value!, token, roundId, player.getCurrentElapsedMs())
                .catch((err) => {
                  errorMessage.value =
                    err instanceof Error ? err.message : 'Failed to resume round playback.';
                });
            } else {
              startUiTimer();
              startSyncInterval();
            }
          },
          onError: handleAudioError,
        },
        startOffsetMs.value,
      );
    } catch (err) {
      const message = err instanceof Error ? err.message : 'Unable to resume audio playback.';
      audioErrorMessage.value = message;
      errorMessage.value = message;
    } finally {
      busyAction.value = false;
    }
  }

  async function handleAutoAdvanceChange(): Promise<void> {
    if (!roomCode.value) {
      return;
    }

    const clampedMs = summaryDurationMs.value;
    summaryDelaySeconds.value = Math.round(clampedMs / 1000);

    try {
      await gameHubClient.setAutoAdvance(
        roomCode.value,
        requireHostToken(),
        autoAdvanceEnabled.value,
        clampedMs,
      );
      if (isSummaryStage.value) {
        startSummaryCountdown();
      }
    } catch (err) {
      errorMessage.value = err instanceof Error ? err.message : 'Failed to update auto-advance.';
    }
  }

  async function advanceSummaryStage(isSongAdvance: boolean): Promise<void> {
    if (!roomCode.value) {
      return;
    }
    busyAction.value = true;
    errorMessage.value = null;
    stopSummaryTimer();

    try {
      if (audioPlayer) {
        audioStatus.value = 'fading';
        await audioPlayer.fadeOutToStop(SUMMARY_FADE_OUT_MS);
      }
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

  function handleNextSong(): Promise<void> {
    return advanceSummaryStage(true);
  }

  function handleNextRound(): Promise<void> {
    return advanceSummaryStage(false);
  }

  async function handleFinishGame(): Promise<void> {
    if (!roomCode.value) {
      return;
    }
    busyAction.value = true;
    errorMessage.value = null;
    stopSummaryTimer();

    try {
      if (audioPlayer) {
        audioStatus.value = 'fading';
        await audioPlayer.fadeOutToStop(SUMMARY_FADE_OUT_MS);
      }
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

  function handlePlayAgain(): void {
    stopAllTimers();
    audioPlayer?.dispose();
    audioPlayer = null;
    audioPlayerProvider = null;
    confirmedRoundId = null;

    if (roomCode.value) {
      clearHostToken(roomCode.value);
    }

    roomCode.value = null;
    hostToken.value = null;
    status.value = RoomStatus.Lobby;
    roundNumber.value = 0;
    gameRoundNumber.value = 0;
    songNumber.value = 0;
    roundPlans.value = [];
    currentRoundId.value = null;
    currentTitleMask.value = '';
    currentArtistMask.value = '';
    elapsedMs.value = 0;
    topPlayers.value = [];
    lobbyPlayersPage.value = [];
    lobbyPage.value = 1;
    lobbyTotalPages.value = 1;
    lobbyPlayersLoaded.value = false;
    activePlayerCount.value = 0;
    roundSummary.value = null;
    stageSummary.value = null;
    fullScoreboards.value = null;
    finalStandings.value = [];
    qrCodeDataUrl.value = null;
    audioUnlocked.value = false;
    audioStatus.value = 'idle';
    needsAudioResume.value = false;
    errorMessage.value = null;
    audioErrorMessage.value = null;
    autoJoinAttemptedForParam = null;

    void router.replace({ name: 'host' });
  }

  async function maybeRecoverRouteRoom(): Promise<void> {
    if (!authStore.initialized || !authStore.isAuthenticated) {
      return;
    }

    if (hostDisplayName.value === 'Host' && authStore.displayName) {
      hostDisplayName.value = authStore.displayName;
    }

    const rawParam = typeof route.params.roomCode === 'string' ? route.params.roomCode : '';
    const paramCode = normalizeRoomCode(rawParam);
    if (paramCode && paramCode !== roomCode.value && autoJoinAttemptedForParam !== paramCode) {
      autoJoinAttemptedForParam = paramCode;
      await rejoinOrRecoverRoom(paramCode);
    }
  }

  function cleanup(): void {
    stopAllTimers();
    for (const unsubscribe of unsubscribers) {
      unsubscribe();
    }
    unsubscribers.length = 0;
    audioPlayer?.dispose();
    audioPlayer = null;
  }

  return {
    hostDisplayName,
    totalRoundsInput,
    songsPerRoundInput,
    scoringModeInput,
    providerTypeInput,
    customizePerRound,
    perRoundOverrides,
    autoAdvanceEnabled,
    summaryDelaySeconds,
    rejoinCodeInput,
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
    roundPlans,
    currentRoundId,
    currentTitleMask,
    currentArtistMask,
    elapsedMs,
    durationMs,
    activePlayerCount,
    topPlayers,
    lobbyPlayersPage,
    lobbyPage,
    lobbyTotalPages,
    lobbyPlayersLoaded,
    roundSummary,
    stageSummary,
    fullScoreboards,
    finalStandings,
    audioStatus,
    needsAudioResume,
    qrCodeDataUrl,
    copiedJoinLink,
    busyAction,
    reconnecting,
    errorMessage,
    audioErrorMessage,
    summaryRemainingMs,
    joinUrl,
    timeRemainingMs,
    progressPercent,
    currentRoundPlan,
    hasMoreSongsInRound,
    isFinalRound,
    primaryBoardTitle,
    secondaryBoardTitle,
    primaryBoardPlayers,
    secondaryBoardPlayers,
    spotifySelectionMissing,
    statusBadge,
    ...spotify,
    registerHubListeners,
    loadLobbyPlayersPage,
    handleCreateRoom,
    rejoinOrRecoverRoom,
    handleEnableAudioAndStart,
    handleResumeAudioClick,
    handleAutoAdvanceChange,
    handleNextSong,
    handleNextRound,
    handleFinishGame,
    handleScoreboardRevealComplete,
    handlePlayAgain,
    copyJoinLink,
    maybeRecoverRouteRoom,
    cleanup,
  };
}
