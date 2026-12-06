<script setup lang="ts">
import { computed, onMounted, onServerPrefetch, onUnmounted, ref, watch } from 'vue';
import { useRoute, useRouter } from 'vue-router';
import QRCode from 'qrcode';
import {
  createHostAudioPlayer,
  isSpotifyDrmSupported,
  type IHostAudioPlayer,
} from '@/audio/HostAudioPlayer';
import LeaderboardPanel from '@/components/LeaderboardPanel.vue';
import RevealBoard from '@/components/RevealBoard.vue';
import { gameHubClient } from '@/services/gameHubClient';
import { normalizeLocalReturnUrl, useAuthStore } from '@/stores/useAuthStore';
import {
  type HostAudioStatus,
  type MusicProviderInfo,
  type MusicProviderType,
  type PlayerSolvedNotificationPayload,
  type PlayerSummaryDto,
  RoomStatus,
  type RoomSyncSnapshotDto,
  type RoundSummaryInfo,
  type SpotifyPlaylistSummary,
} from '@/types/game';
import {
  applyRevealsToDualMasks,
  clampSummaryDurationMs,
  clampTotalRounds,
  DEFAULT_ROUND_DURATION_MS,
  DEFAULT_SUMMARY_DURATION_MS,
  DEFAULT_TOTAL_ROUNDS,
  formatDurationMs,
  MAX_SUMMARY_DURATION_MS,
  MAX_TOTAL_ROUNDS,
  MIN_SUMMARY_DURATION_MS,
  MIN_TOTAL_ROUNDS,
} from '@/utils/maskUtils';
import {
  clearHostToken,
  fetchJson,
  getHostToken,
  normalizeRoomCode,
  setHostToken,
} from '@/utils/sessionStorage';

interface SolveFeedEntry extends PlayerSolvedNotificationPayload {
  id: string;
  roundNumber: number;
}

const SYNC_INTERVAL_MS = 2000;
const UI_TICK_MS = 250;
const SUMMARY_FADE_OUT_MS = 700;
const GAME_END_FADE_OUT_MS = 600;

const route = useRoute();
const router = useRouter();
const authStore = useAuthStore();

// Create / Rejoin form state
const hostDisplayName = ref('Host');
const totalRoundsInput = ref(DEFAULT_TOTAL_ROUNDS);
const providerTypeInput = ref<MusicProviderType>('local');
const autoAdvanceEnabled = ref(false);
const summaryDelaySeconds = ref(DEFAULT_SUMMARY_DURATION_MS / 1000);
const rejoinCodeInput = ref('');
const spotifyConfigured = ref<boolean | null>(null);
const spotifyConnected = ref<boolean | null>(null);
const spotifyDrmAvailable = ref<boolean | null>(null);
const spotifyPlaylists = ref<SpotifyPlaylistSummary[]>([]);
const selectedSpotifyPlaylistId = ref('');
const loadingSpotifyPlaylists = ref(false);
const disconnectingSpotify = ref(false);
const spotifyBannerSuccess = ref<string | null>(null);
const spotifyBannerError = ref<string | null>(null);

// Active room state
const roomCode = ref<string | null>(null);
const hostToken = ref<string | null>(null);
const status = ref<RoomStatus>(RoomStatus.Lobby);
const roundNumber = ref(0);
const totalRounds = ref(DEFAULT_TOTAL_ROUNDS);
const currentRoundId = ref<string | null>(null);
const currentTitleMask = ref('');
const currentArtistMask = ref('');
const elapsedMs = ref(0);
const durationMs = ref(DEFAULT_ROUND_DURATION_MS);
const activePlayerCount = ref(0);
const topPlayers = ref<PlayerSummaryDto[]>([]);
const solveFeed = ref<SolveFeedEntry[]>([]);
const roundSummary = ref<RoundSummaryInfo | null>(null);
const finalStandings = ref<PlayerSummaryDto[]>([]);

// Audio & playback state
const playbackProvider = ref<MusicProviderType>('local');
const playbackUri = ref<string | null>(null);
const startOffsetMs = ref(0);
const hostLastKnownAudioOffsetMs = ref<number | null>(null);
const audioUnlocked = ref(false);
const audioStatus = ref<HostAudioStatus>('idle');
const needsAudioResume = ref(false);

// UI feedback state
const qrCodeDataUrl = ref<string | null>(null);
const copiedJoinLink = ref(false);
const busyAction = ref(false);
const reconnecting = ref(false);
const errorMessage = ref<string | null>(null);
const audioErrorMessage = ref<string | null>(null);
const summaryRemainingMs = ref(0);

let audioPlayer: IHostAudioPlayer | null = null;
let audioPlayerProvider: MusicProviderType | null = null;
let confirmedRoundId: string | null = null;
let syncTimerId: ReturnType<typeof setInterval> | null = null;
let uiTimerId: ReturnType<typeof setInterval> | null = null;
let summaryTimerId: ReturnType<typeof setInterval> | null = null;
let lastUiTickAtMs = 0;
let lastSummaryTickAtMs = 0;
let autoJoinAttemptedForParam: string | null = null;
const unsubscribers: Array<() => void> = [];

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

const summaryDurationMs = computed(() => clampSummaryDurationMs(summaryDelaySeconds.value * 1000));

const isFinalRound = computed(() => roundNumber.value >= totalRounds.value && totalRounds.value > 0);

const spotifySelectionMissing = computed(
  () =>
    providerTypeInput.value === 'spotify' &&
    (!spotifyConnected.value || !selectedSpotifyPlaylistId.value),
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

function stopUiTimer(): void {
  if (uiTimerId !== null) {
    clearInterval(uiTimerId);
    uiTimerId = null;
  }
}

function stopSummaryTimer(): void {
  if (summaryTimerId !== null) {
    clearInterval(summaryTimerId);
    summaryTimerId = null;
  }
}

function stopAllTimers(): void {
  stopSyncInterval();
  stopUiTimer();
  stopSummaryTimer();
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

function startSummaryCountdown(): void {
  stopSummaryTimer();
  if (!autoAdvanceEnabled.value) {
    summaryRemainingMs.value = 0;
    return;
  }

  summaryRemainingMs.value = summaryDurationMs.value;
  lastSummaryTickAtMs = Date.now();
  summaryTimerId = setInterval(() => {
    if (status.value !== RoomStatus.RoundSummary || !autoAdvanceEnabled.value) {
      stopSummaryTimer();
      return;
    }
    const now = Date.now();
    const delta = Math.max(0, now - lastSummaryTickAtMs);
    lastSummaryTickAtMs = now;
    summaryRemainingMs.value = Math.max(0, summaryRemainingMs.value - delta);
  }, UI_TICK_MS);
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
      color: {
        dark: '#0c0e17',
        light: '#ffffff',
      },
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
  roomCode.value = snapshot.roomCode;
  status.value = snapshot.status;
  roundNumber.value = snapshot.roundNumber;
  totalRounds.value = snapshot.totalRounds;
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
  } else if (snapshot.status === RoomStatus.RoundSummary) {
    stopSyncInterval();
    stopUiTimer();
    needsAudioResume.value = false;
  } else if (snapshot.status === RoomStatus.Finished) {
    stopAllTimers();
    finalStandings.value = snapshot.topPlayers;
    needsAudioResume.value = false;
    fadeAndStopAudioOnGameEnd();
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
            handleAudioError(err instanceof Error ? err : new Error('Audio playback requires user click.'));
          });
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
        roundSummary.value = null;
        solveFeed.value = [];
        needsAudioResume.value = false;

        startUiTimer();
        startSyncInterval();
      },
      RevealCharacters: (roundId, reveals) => {
        if (roundId === currentRoundId.value) {
          const updated = applyRevealsToDualMasks(currentTitleMask.value, currentArtistMask.value, reveals);
          currentTitleMask.value = updated.titleMask;
          currentArtistMask.value = updated.artistMask;
        }
      },
      PlayerSolvedNotification: (playerId, displayName, target, pointsAwarded, totalScore, solveTimeMs, fullySolved) => {
        solveFeed.value = [
          {
            id: `${playerId}-${target}-${Date.now()}-${solveFeed.value.length}`,
            playerId,
            displayName,
            target,
            pointsAwarded,
            totalScore,
            solveTimeMs,
            fullySolved,
            roundNumber: roundNumber.value,
          },
          ...solveFeed.value.slice(0, 29),
        ];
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
        // Keep current track playing during RoundSummary!
        stopSyncInterval();
        stopUiTimer();
        status.value = RoomStatus.RoundSummary;
        roundSummary.value = { roundId, title, artist, albumArtUrl, leaderboard };
        topPlayers.value = leaderboard;
        needsAudioResume.value = false;
        startSummaryCountdown();
      },
      GameEnded: (totalRoundsCount, finalLeaderboard) => {
        stopAllTimers();
        status.value = RoomStatus.Finished;
        totalRounds.value = totalRoundsCount;
        finalStandings.value = finalLeaderboard;
        topPlayers.value = finalLeaderboard;
        needsAudioResume.value = false;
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
      if (!roomCode.value) {
        return;
      }
      await rejoinOrRecoverRoom(roomCode.value);
    }),
  );
}

async function handleCreateRoom(): Promise<void> {
  if (!authStore.isAuthenticated) {
    authStore.login(route.fullPath || '/host');
    return;
  }

  if (providerTypeInput.value === 'spotify') {
    if (!spotifyConnected.value) {
      errorMessage.value = 'Connect your Spotify Premium account before creating a Spotify room.';
      return;
    }
    if (!selectedSpotifyPlaylistId.value) {
      errorMessage.value = 'Select a Spotify playlist before creating a room.';
      return;
    }
  }

  busyAction.value = true;
  errorMessage.value = null;

  try {
    const clampedRounds = clampTotalRounds(totalRoundsInput.value);
    totalRoundsInput.value = clampedRounds;
    const hostName = hostDisplayName.value.trim() || authStore.displayName || 'Host';
    const externalPlaylistId =
      providerTypeInput.value === 'spotify' ? selectedSpotifyPlaylistId.value : null;

    const created = await gameHubClient.createRoom(
      hostName,
      clampedRounds,
      providerTypeInput.value,
      externalPlaylistId,
    );

    setHostToken(created.roomCode, created.hostToken);
    roomCode.value = created.roomCode;
    hostToken.value = created.hostToken;
    status.value = RoomStatus.Lobby;
    roundNumber.value = 0;
    totalRounds.value = clampedRounds;
    playbackProvider.value = providerTypeInput.value;
    topPlayers.value = [];
    activePlayerCount.value = 0;
    solveFeed.value = [];
    roundSummary.value = null;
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
    if (status.value === RoomStatus.RoundSummary) {
      startSummaryCountdown();
    }
  } catch (err) {
    errorMessage.value = err instanceof Error ? err.message : 'Failed to update auto-advance.';
  }
}

async function handleNextRound(): Promise<void> {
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
    if ((status.value as RoomStatus) !== RoomStatus.RoundSummary) {
      return;
    }
    await gameHubClient.startNextRound(roomCode.value, requireHostToken());
  } catch (err) {
    errorMessage.value = err instanceof Error ? err.message : 'Failed to start next round.';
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
    if (audioPlayer) {
      audioStatus.value = 'fading';
      await audioPlayer.fadeOutToStop(SUMMARY_FADE_OUT_MS);
    }
    if ((status.value as RoomStatus) !== RoomStatus.RoundSummary) {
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
  currentRoundId.value = null;
  currentTitleMask.value = '';
  currentArtistMask.value = '';
  elapsedMs.value = 0;
  topPlayers.value = [];
  activePlayerCount.value = 0;
  solveFeed.value = [];
  roundSummary.value = null;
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

function getSingleQueryParam(value: unknown): string | null {
  if (typeof value === 'string') {
    return value;
  }
  if (Array.isArray(value) && typeof value[0] === 'string') {
    return value[0];
  }
  return null;
}

function formatSpotifyErrorMessage(code: string): string {
  switch (code.trim()) {
    case 'access_denied':
      return 'Spotify authorization was cancelled. Connect Spotify Premium to host with Spotify.';
    case 'invalid_state':
    case 'expired_state':
    case 'state_mismatch':
    case 'invalid_oauth_state':
      return 'Spotify sign-in session expired. Please try connecting Spotify again.';
    case 'not_configured':
    case 'auth_not_configured':
    case 'spotify_not_configured':
      return 'Spotify OAuth is not configured on this server yet.';
    case 'spotify_not_premium':
      return 'Spotify Premium is required to host games with Spotify Web Playback.';
    case 'token_exchange_failed':
    case 'token_response_invalid':
    case 'profile_lookup_failed':
    case 'profile_response_invalid':
    case 'oauth_failed':
      return 'Unable to complete Spotify sign-in. Please try again.';
    default:
      return 'Unable to link Spotify account. Please try again.';
  }
}

function syncSpotifyQueryBanners(): void {
  const connectedParam = getSingleQueryParam(route.query.spotifyConnected);
  const errorParam = getSingleQueryParam(route.query.spotifyError);

  if (connectedParam === '1' || connectedParam === 'true') {
    spotifyBannerSuccess.value =
      'Spotify Premium connected! Select a playlist below to host a game.';
    spotifyBannerError.value = null;
    providerTypeInput.value = 'spotify';
  }

  if (errorParam) {
    spotifyBannerError.value = formatSpotifyErrorMessage(errorParam);
    spotifyBannerSuccess.value = null;
    providerTypeInput.value = 'spotify';
  }
}

function handleConnectSpotify(): void {
  const returnUrl = normalizeLocalReturnUrl('/host');
  const connectUrl = `/api/music/spotify/connect?returnUrl=${encodeURIComponent(returnUrl)}`;
  if (typeof globalThis.location?.assign === 'function') {
    globalThis.location.assign(connectUrl);
  }
}

async function fetchSpotifyPlaylists(): Promise<void> {
  if (!authStore.isAuthenticated || !spotifyConnected.value) {
    spotifyPlaylists.value = [];
    selectedSpotifyPlaylistId.value = '';
    return;
  }

  loadingSpotifyPlaylists.value = true;
  try {
    const playlists = await fetchJson<SpotifyPlaylistSummary[]>('/api/music/spotify/playlists');
    const normalized = Array.isArray(playlists) ? playlists : [];
    spotifyPlaylists.value = normalized;
    if (
      normalized.length > 0 &&
      !normalized.some((playlist) => playlist.id === selectedSpotifyPlaylistId.value)
    ) {
      selectedSpotifyPlaylistId.value = normalized[0]!.id;
    } else if (normalized.length === 0) {
      selectedSpotifyPlaylistId.value = '';
    }
  } catch (err) {
    spotifyPlaylists.value = [];
    selectedSpotifyPlaylistId.value = '';
    spotifyBannerError.value =
      err instanceof Error ? err.message : 'Unable to load your Spotify playlists.';
  } finally {
    loadingSpotifyPlaylists.value = false;
  }
}

async function handleDisconnectSpotify(): Promise<void> {
  disconnectingSpotify.value = true;
  errorMessage.value = null;
  spotifyBannerSuccess.value = null;
  spotifyBannerError.value = null;

  try {
    await fetchJson<unknown>('/api/music/spotify/disconnect', {
      method: 'DELETE',
    });
    spotifyConnected.value = false;
    spotifyPlaylists.value = [];
    selectedSpotifyPlaylistId.value = '';
    spotifyBannerSuccess.value = 'Spotify account disconnected.';
  } catch (err) {
    spotifyBannerError.value =
      err instanceof Error ? err.message : 'Failed to disconnect Spotify account.';
  } finally {
    disconnectingSpotify.value = false;
  }
}

async function probeMusicProviders(): Promise<void> {
  try {
    const providers = await fetchJson<MusicProviderInfo[]>('/api/music/providers');
    const spotify = Array.isArray(providers)
      ? providers.find((p) => p.providerType === 'spotify')
      : undefined;
    spotifyConfigured.value = Boolean(spotify?.configured);
    spotifyConnected.value = Boolean(spotify?.connected);
  } catch {
    // Music provider API may not be present yet; gracefully default to not linked.
    spotifyConfigured.value = false;
    spotifyConnected.value = false;
  }

  if (spotifyConnected.value && authStore.isAuthenticated) {
    await fetchSpotifyPlaylists();
  } else {
    spotifyPlaylists.value = [];
    selectedSpotifyPlaylistId.value = '';
  }

  try {
    spotifyDrmAvailable.value = await isSpotifyDrmSupported();
  } catch {
    spotifyDrmAvailable.value = false;
  }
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

watch(
  () => [route.query.spotifyConnected, route.query.spotifyError],
  () => {
    syncSpotifyQueryBanners();
  },
  { immediate: true },
);

watch(
  () => [authStore.initialized, authStore.isAuthenticated, route.params.roomCode],
  () => {
    if (authStore.initialized && !authStore.isAuthenticated && roomCode.value) {
      handlePlayAgain();
      return;
    }
    void maybeRecoverRouteRoom();
  },
  { immediate: true },
);

onServerPrefetch(() => probeMusicProviders());

onMounted(() => {
  registerHubListeners();
  if (!authStore.initialized) {
    void authStore.fetchMe().then(() => probeMusicProviders());
  } else {
    void probeMusicProviders();
  }
});

onUnmounted(() => {
  stopAllTimers();
  for (const unsubscribe of unsubscribers) {
    unsubscribe();
  }
  unsubscribers.length = 0;
  audioPlayer?.dispose();
  audioPlayer = null;
});

defineExpose({
  providerTypeInput,
  spotifyConfigured,
  spotifyConnected,
  spotifyPlaylists,
  selectedSpotifyPlaylistId,
  probeMusicProviders,
  fetchSpotifyPlaylists,
  handleCreateRoom,
  handleDisconnectSpotify,
  handleConnectSpotify,
});
</script>

<template>
  <div class="mx-auto w-100" style="max-width: 68rem">
    <!-- Auth Gate -->
    <section
      v-if="!authStore.initialized"
      class="ms-card p-5 text-center mx-auto my-4"
      style="max-width: 34rem"
    >
      <div class="spinner-border text-warning mb-3" role="status">
        <span class="visually-hidden">Checking session...</span>
      </div>
      <p class="text-secondary mb-0">Verifying your host session...</p>
    </section>

    <section
      v-else-if="!authStore.isAuthenticated"
      class="ms-card p-4 p-md-5 text-center mx-auto my-4"
      style="max-width: 36rem"
    >
      <div class="mb-3">
        <i class="bi bi-broadcast-pin display-4 text-warning"></i>
      </div>
      <h1 class="h3 fw-bold mb-2">Sign In to Host a Room</h1>
      <p class="text-secondary mb-4">
        Hosts sign in with Logto to create rooms, stream audio through venue speakers, and recover
        active rounds seamlessly across browser refreshes.
      </p>
      <button
        type="button"
        class="btn btn-warning btn-lg fw-bold text-dark px-4"
        @click="authStore.login(route.fullPath || '/host')"
      >
        <i class="bi bi-box-arrow-in-right me-2"></i>Sign In with Logto
      </button>
    </section>

    <!-- Create / Rejoin Room Setup -->
    <div v-else-if="!roomCode" class="row g-4 align-items-start">
      <div class="col-12 col-lg-7">
        <section class="ms-card p-4">
          <div class="d-flex justify-content-between align-items-center mb-3">
            <h1 class="h4 fw-bold mb-0">
              <i class="bi bi-plus-circle-fill text-warning me-2"></i>Create a Game Room
            </h1>
            <span class="badge text-bg-dark border border-secondary-subtle">
              Host: {{ authStore.displayName }}
            </span>
          </div>

          <div
            v-if="spotifyBannerSuccess"
            class="alert alert-success py-2 small d-flex justify-content-between align-items-center gap-2"
          >
            <span><i class="bi bi-check-circle-fill me-2"></i>{{ spotifyBannerSuccess }}</span>
            <button
              type="button"
              class="btn-close btn-close-white btn-sm"
              aria-label="Dismiss Spotify notification"
              @click="spotifyBannerSuccess = null"
            ></button>
          </div>

          <div
            v-if="spotifyBannerError"
            class="alert alert-warning py-2 small d-flex justify-content-between align-items-center gap-2"
          >
            <span>
              <i class="bi bi-exclamation-triangle-fill me-2"></i>{{ spotifyBannerError }}
            </span>
            <button
              type="button"
              class="btn-close btn-close-white btn-sm"
              aria-label="Dismiss Spotify error"
              @click="spotifyBannerError = null"
            ></button>
          </div>

          <div v-if="errorMessage" class="alert alert-danger py-2 small">
            <i class="bi bi-exclamation-triangle-fill me-2"></i>{{ errorMessage }}
          </div>

          <form class="d-flex flex-column gap-3" @submit.prevent="handleCreateRoom">
            <div>
              <label for="hostDisplayNameInput" class="form-label small text-secondary fw-semibold">
                Host Display Name
              </label>
              <input
                id="hostDisplayNameInput"
                v-model="hostDisplayName"
                type="text"
                maxlength="40"
                required
                class="form-control bg-dark text-light border-secondary"
              />
            </div>

            <div>
              <div class="d-flex justify-content-between align-items-center mb-1">
                <label for="totalRoundsRange" class="form-label small text-secondary fw-semibold mb-0">
                  Total Rounds
                </label>
                <span class="badge text-bg-warning text-dark">{{ totalRoundsInput }} rounds</span>
              </div>
              <input
                id="totalRoundsRange"
                v-model.number="totalRoundsInput"
                type="range"
                :min="MIN_TOTAL_ROUNDS"
                :max="MAX_TOTAL_ROUNDS"
                step="1"
                class="form-range"
              />
              <div class="d-flex justify-content-between text-secondary small">
                <span>{{ MIN_TOTAL_ROUNDS }}</span>
                <span>{{ MAX_TOTAL_ROUNDS }}</span>
              </div>
            </div>

            <div>
              <label class="form-label small text-secondary fw-semibold">Music Source</label>
              <div class="row g-2">
                <div class="col-12 col-sm-6">
                  <button
                    type="button"
                    class="btn w-100 text-start p-3 border"
                    :class="
                      providerTypeInput === 'local'
                        ? 'btn-outline-warning border-warning bg-warning bg-opacity-10 text-light'
                        : 'btn-outline-secondary text-light'
                    "
                    @click="providerTypeInput = 'local'"
                  >
                    <div class="fw-semibold">
                      <i class="bi bi-disc me-2 text-warning"></i>Built-in Demo Pack
                    </div>
                    <div class="small text-secondary mt-1">Instant MP3 tracks via /media</div>
                  </button>
                </div>
                <div class="col-12 col-sm-6">
                  <button
                    type="button"
                    class="btn w-100 text-start p-3 border"
                    :class="
                      providerTypeInput === 'spotify'
                        ? 'btn-outline-success border-success bg-success bg-opacity-10 text-light'
                        : 'btn-outline-secondary text-light'
                    "
                    @click="providerTypeInput = 'spotify'"
                  >
                    <div class="fw-semibold">
                      <i class="bi bi-spotify me-2 text-success"></i>Spotify Premium
                    </div>
                    <div class="small text-secondary mt-1">Desktop browser Web Playback</div>
                  </button>
                </div>
              </div>

              <div v-if="providerTypeInput === 'spotify'" class="ms-subcard p-3 mt-2">
                <div v-if="spotifyConnected" class="d-flex flex-column gap-3">
                  <div class="d-flex justify-content-between align-items-center flex-wrap gap-2">
                    <span class="badge text-bg-success px-2 py-1">
                      <i class="bi bi-check-circle-fill me-1"></i>Spotify Connected
                    </span>
                    <button
                      type="button"
                      class="btn btn-sm btn-outline-danger"
                      :disabled="disconnectingSpotify || busyAction"
                      @click="handleDisconnectSpotify"
                    >
                      <span
                        v-if="disconnectingSpotify"
                        class="spinner-border spinner-border-sm me-1"
                      ></span>
                      <i v-else class="bi bi-link-45deg me-1"></i>Disconnect
                    </button>
                  </div>

                  <div
                    v-if="spotifyDrmAvailable === false"
                    class="alert alert-warning py-2 px-3 mb-0 small"
                  >
                    <i class="bi bi-exclamation-triangle-fill me-1"></i>
                    Widevine DRM (EME) was not detected in this browser. Spotify Web Playback
                    requires a supported desktop browser with DRM enabled.
                  </div>

                  <div>
                    <div class="d-flex justify-content-between align-items-center mb-1">
                      <label
                        for="spotifyPlaylistSelect"
                        class="form-label small text-secondary fw-semibold mb-0"
                      >
                        Playlist
                      </label>
                      <button
                        type="button"
                        class="btn btn-sm btn-outline-light py-0 px-2"
                        :disabled="loadingSpotifyPlaylists || busyAction"
                        @click="fetchSpotifyPlaylists"
                      >
                        <span
                          v-if="loadingSpotifyPlaylists"
                          class="spinner-border spinner-border-sm me-1"
                        ></span>
                        <i v-else class="bi bi-arrow-clockwise me-1"></i>Refresh
                      </button>
                    </div>

                    <div v-if="loadingSpotifyPlaylists" class="small text-secondary py-2">
                      <span class="spinner-border spinner-border-sm me-2"></span>Loading playlists...
                    </div>
                    <div v-else-if="spotifyPlaylists.length === 0" class="small text-warning py-1">
                      No Spotify playlists found on this account. Create or follow a playlist on
                      Spotify, then click Refresh.
                    </div>
                    <select
                      v-else
                      id="spotifyPlaylistSelect"
                      v-model="selectedSpotifyPlaylistId"
                      class="form-select bg-dark text-light border-secondary"
                    >
                      <option disabled value="">Select a playlist...</option>
                      <option
                        v-for="playlist in spotifyPlaylists"
                        :key="playlist.id"
                        :value="playlist.id"
                      >
                        {{ playlist.name }} ({{ playlist.trackCount }} tracks){{
                          playlist.ownerName ? ` — ${playlist.ownerName}` : ''
                        }}
                      </option>
                    </select>
                  </div>
                </div>

                <div v-else class="d-flex flex-column gap-2">
                  <div class="small text-secondary">
                    <i class="bi bi-spotify text-success me-1"></i>
                    Link your Spotify Premium account to choose one of your playlists and stream
                    tracks through this browser.
                  </div>

                  <div
                    v-if="spotifyConfigured === false"
                    class="alert alert-secondary py-2 px-3 mb-0 small"
                  >
                    <i class="bi bi-info-circle me-1"></i>
                    Spotify OAuth is not configured on this server yet. You can still host
                    immediately using the Built-in Demo Pack.
                  </div>

                  <div>
                    <button
                      type="button"
                      class="btn btn-success fw-semibold"
                      :disabled="busyAction || spotifyConfigured === false"
                      @click="handleConnectSpotify"
                    >
                      <i class="bi bi-spotify me-2"></i>Connect Spotify Premium
                    </button>
                  </div>
                </div>
              </div>
            </div>

            <div class="ms-subcard p-3">
              <div class="form-check form-switch">
                <input
                  id="setupAutoAdvance"
                  v-model="autoAdvanceEnabled"
                  class="form-check-input"
                  type="checkbox"
                  role="switch"
                />
                <label class="form-check-label fw-semibold" for="setupAutoAdvance">
                  Auto-advance after Round Summary
                </label>
              </div>
              <div class="small text-secondary mt-1">
                When disabled (default), you advance rounds manually with Next Round.
              </div>

              <div v-if="autoAdvanceEnabled" class="mt-3">
                <div class="d-flex justify-content-between small text-secondary mb-1">
                  <span>Summary Delay</span>
                  <span class="text-light fw-semibold">{{ summaryDelaySeconds }}s</span>
                </div>
                <input
                  v-model.number="summaryDelaySeconds"
                  type="range"
                  :min="MIN_SUMMARY_DURATION_MS / 1000"
                  :max="MAX_SUMMARY_DURATION_MS / 1000"
                  step="1"
                  class="form-range"
                />
              </div>
            </div>

            <button
              type="submit"
              class="btn btn-warning btn-lg fw-bold text-dark"
              :disabled="busyAction || spotifySelectionMissing"
            >
              <span v-if="busyAction" class="spinner-border spinner-border-sm me-2"></span>
              <i v-else class="bi bi-rocket-takeoff me-2"></i>Create Room
            </button>
          </form>
        </section>
      </div>

      <div class="col-12 col-lg-5">
        <section class="ms-card p-4">
          <h2 class="h5 fw-bold mb-2">
            <i class="bi bi-arrow-repeat text-info me-2"></i>Rejoin Existing Room
          </h2>
          <p class="text-secondary small mb-3">
            Lost your tab or refreshed? Enter your room code to recover host control using your
            authenticated account.
          </p>

          <form
            class="d-flex flex-column gap-2"
            @submit.prevent="rejoinOrRecoverRoom(rejoinCodeInput)"
          >
            <input
              v-model="rejoinCodeInput"
              type="text"
              maxlength="12"
              placeholder="Room Code (e.g. ABCD)"
              class="form-control bg-dark text-light border-secondary ms-room-code text-uppercase"
            />
            <button
              type="submit"
              class="btn btn-outline-info fw-semibold"
              :disabled="busyAction || !rejoinCodeInput.trim()"
            >
              <i class="bi bi-box-arrow-in-right me-2"></i>Rejoin / Recover Host
            </button>
          </form>
        </section>
      </div>
    </div>

    <!-- Active Host Room -->
    <div v-else class="d-flex flex-column gap-3">
      <!-- Top Header Bar -->
      <section class="ms-card p-3 p-md-4">
        <div class="d-flex justify-content-between align-items-center flex-wrap gap-3">
          <div class="d-flex align-items-center gap-3 flex-wrap">
            <div>
              <div class="small text-uppercase text-secondary fw-semibold">Room Code</div>
              <div class="fs-2 ms-room-code text-warning lh-1">{{ roomCode }}</div>
            </div>
            <span class="badge px-3 py-2" :class="statusBadge.cls">{{ statusBadge.text }}</span>
            <span v-if="roundNumber > 0" class="badge text-bg-dark border border-secondary px-3 py-2">
              Round {{ roundNumber }} / {{ totalRounds }}
            </span>
            <span class="badge text-bg-dark border border-secondary px-3 py-2">
              <i class="bi bi-people-fill me-1 text-info"></i>{{ activePlayerCount }} players
            </span>
          </div>

          <div class="d-flex align-items-center gap-2 flex-wrap">
            <span v-if="reconnecting" class="badge text-bg-warning text-dark">
              <i class="bi bi-wifi-off me-1"></i>Reconnecting...
            </span>
            <button type="button" class="btn btn-sm btn-outline-light" @click="copyJoinLink">
              <i class="bi me-1" :class="copiedJoinLink ? 'bi-check-lg text-success' : 'bi-clipboard'"></i>
              {{ copiedJoinLink ? 'Copied!' : 'Copy Join Link' }}
            </button>
          </div>
        </div>

        <div v-if="errorMessage" class="alert alert-danger py-2 px-3 mt-3 mb-0 small">
          <i class="bi bi-exclamation-triangle-fill me-2"></i>{{ errorMessage }}
        </div>
      </section>

      <!-- Mid-Round Audio Resume / Gesture Prompt -->
      <section
        v-if="needsAudioResume && (status === RoomStatus.Playing || status === RoomStatus.Paused || status === RoomStatus.Buffering)"
        class="alert alert-warning d-flex justify-content-between align-items-center flex-wrap gap-3 mb-0"
      >
        <div>
          <div class="fw-bold">
            <i class="bi bi-volume-up-fill me-2"></i>Audio Playback Needs User Interaction
          </div>
          <div class="small">
            {{
              audioErrorMessage ||
                'Browsers require a click after refresh or pause to resume speaker audio.'
            }}
          </div>
        </div>
        <button
          type="button"
          class="btn btn-dark fw-bold"
          :disabled="busyAction"
          @click="handleResumeAudioClick"
        >
          <i class="bi bi-play-fill me-1"></i>Click to Resume Audio
        </button>
      </section>

      <!-- LOBBY -->
      <div v-if="status === RoomStatus.Lobby" class="row g-3">
        <div class="col-12 col-lg-5">
          <section class="ms-card p-4 text-center h-100 d-flex flex-column justify-content-between gap-3">
            <div>
              <h2 class="h5 fw-bold mb-1">Invite Players</h2>
              <p class="text-secondary small mb-3">
                Scan the QR code or share <code>/play/{{ roomCode }}</code>
              </p>
              <div v-if="qrCodeDataUrl" class="ms-qr-frame mb-3">
                <img :src="qrCodeDataUrl" :alt="`QR code to join room ${roomCode}`" width="200" height="200" />
              </div>
              <div class="small text-secondary text-break">{{ joinUrl }}</div>
            </div>

            <div class="ms-subcard p-3 text-start">
              <div class="form-check form-switch">
                <input
                  id="lobbyAutoAdvance"
                  v-model="autoAdvanceEnabled"
                  class="form-check-input"
                  type="checkbox"
                  role="switch"
                  @change="handleAutoAdvanceChange"
                />
                <label class="form-check-label fw-semibold" for="lobbyAutoAdvance">
                  Auto-Advance Round Summary
                </label>
              </div>
              <div v-if="autoAdvanceEnabled" class="mt-2">
                <label class="small text-secondary d-flex justify-content-between mb-1">
                  <span>Summary Delay</span>
                  <span class="text-light">{{ summaryDelaySeconds }}s</span>
                </label>
                <input
                  v-model.number="summaryDelaySeconds"
                  type="range"
                  :min="MIN_SUMMARY_DURATION_MS / 1000"
                  :max="MAX_SUMMARY_DURATION_MS / 1000"
                  step="1"
                  class="form-range"
                  @change="handleAutoAdvanceChange"
                />
              </div>
            </div>

            <button
              type="button"
              class="btn btn-warning btn-lg fw-bold text-dark w-100"
              :disabled="busyAction"
              @click="handleEnableAudioAndStart"
            >
              <span v-if="busyAction" class="spinner-border spinner-border-sm me-2"></span>
              <i v-else class="bi bi-volume-up-fill me-2"></i>Enable Audio &amp; Start Round 1
            </button>
          </section>
        </div>

        <div class="col-12 col-lg-7">
          <section class="ms-card p-4 h-100">
            <LeaderboardPanel
              :players="topPlayers"
              title="Joined Players"
              empty-text="Waiting for players to scan the QR code or enter the room code..."
            />
          </section>
        </div>
      </div>

      <!-- BUFFERING / PLAYING / PAUSED -->
      <div
        v-else-if="
          status === RoomStatus.Buffering ||
          status === RoomStatus.Playing ||
          status === RoomStatus.Paused
        "
        class="row g-3"
      >
        <div class="col-12 col-lg-7 d-flex flex-column gap-3">
          <section class="ms-card p-4">
            <div class="d-flex justify-content-between align-items-center mb-2">
              <span class="small text-uppercase text-secondary fw-semibold">
                <i class="bi bi-eye me-1"></i>Live Player Reveal Board
              </span>
              <span class="fw-bold font-monospace">
                {{ formatDurationMs(timeRemainingMs) }} left
              </span>
            </div>

            <div class="progress bg-dark mb-3" style="height: 0.5rem">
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

            <div
              v-if="status === RoomStatus.Buffering"
              class="text-center py-4 text-secondary"
            >
              <div class="spinner-border text-warning mb-2" role="status"></div>
              <div>Buffering track on host speakers...</div>
            </div>

            <template v-else>
              <div v-if="status === RoomStatus.Paused" class="alert alert-warning py-2 small mb-3">
                <i class="bi bi-pause-circle-fill me-1"></i>
                Round paused — guesses are locked until host audio resumes.
              </div>
              <div class="d-flex flex-column gap-3">
                <div>
                  <div class="small text-uppercase text-secondary fw-semibold mb-1">
                    <i class="bi bi-music-note me-1"></i>Song Title
                  </div>
                  <RevealBoard
                    :mask="currentTitleMask"
                    label="Song title reveal board"
                    :is-paused="status === RoomStatus.Paused"
                    compact
                  />
                </div>
                <div>
                  <div class="small text-uppercase text-secondary fw-semibold mb-1">
                    <i class="bi bi-person-fill me-1"></i>Artist
                  </div>
                  <RevealBoard
                    :mask="currentArtistMask"
                    label="Artist reveal board"
                    :is-paused="status === RoomStatus.Paused"
                    compact
                  />
                </div>
              </div>
            </template>

            <div class="d-flex justify-content-between align-items-center mt-3 small text-secondary">
              <span>
                <i class="bi bi-speaker me-1"></i>Audio: {{ audioStatus }}
              </span>
              <span>
                <i class="bi bi-broadcast me-1"></i>2s Sync Heartbeat Active
              </span>
            </div>
          </section>

          <section class="ms-card p-4">
            <h2 class="h6 text-uppercase text-secondary fw-semibold mb-3">
              <i class="bi bi-lightning-fill text-warning me-2"></i>Live Solve Feed
            </h2>
            <div v-if="solveFeed.length === 0" class="text-secondary small">
              No solves yet this round...
            </div>
            <div v-else class="d-flex flex-column gap-2" style="max-height: 16rem; overflow-y: auto">
              <div
                v-for="item in solveFeed"
                :key="item.id"
                class="ms-subcard px-3 py-2 d-flex justify-content-between align-items-center"
              >
                <div>
                  <span class="badge me-2" :class="item.target === 'artist' ? 'text-bg-info' : 'text-bg-warning text-dark'">
                    {{ item.target === 'artist' ? 'Artist' : 'Title' }}
                  </span>
                  <span class="fw-semibold">{{ item.displayName }}</span>
                  <span v-if="item.fullySolved" class="badge text-bg-success ms-2">Both!</span>
                  <span class="text-secondary small ms-2">
                    in {{ (item.solveTimeMs / 1000).toFixed(1) }}s
                  </span>
                </div>
                <span class="badge text-bg-success">+{{ item.pointsAwarded }} pts</span>
              </div>
            </div>
          </section>
        </div>

        <div class="col-12 col-lg-5">
          <section class="ms-card p-4 h-100">
            <LeaderboardPanel :players="topPlayers" title="Top Standings" />
          </section>
        </div>
      </div>

      <!-- ROUND SUMMARY -->
      <div v-else-if="status === RoomStatus.RoundSummary" class="row g-3">
        <div class="col-12 col-lg-5 d-flex flex-column gap-3">
          <section class="ms-card p-4">
            <div class="small text-uppercase text-warning fw-semibold mb-2">
              Now Playing — Round {{ roundNumber }} Answer
            </div>
            <div class="d-flex align-items-center gap-3 mb-3">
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
                <h2 class="h4 fw-bold mb-1 text-truncate">{{ roundSummary?.title || 'Track Complete' }}</h2>
                <div class="text-secondary text-truncate">{{ roundSummary?.artist || '' }}</div>
              </div>
            </div>

            <div class="ms-subcard p-3 mb-3">
              <div class="form-check form-switch">
                <input
                  id="summaryAutoAdvance"
                  v-model="autoAdvanceEnabled"
                  class="form-check-input"
                  type="checkbox"
                  role="switch"
                  @change="handleAutoAdvanceChange"
                />
                <label class="form-check-label fw-semibold" for="summaryAutoAdvance">
                  Auto-Advance
                </label>
              </div>
              <div v-if="autoAdvanceEnabled" class="mt-2 small text-info">
                <i class="bi bi-hourglass-split me-1"></i>
                Advancing automatically in {{ Math.ceil(summaryRemainingMs / 1000) }}s...
              </div>
              <div v-if="autoAdvanceEnabled" class="mt-2">
                <input
                  v-model.number="summaryDelaySeconds"
                  type="range"
                  :min="MIN_SUMMARY_DURATION_MS / 1000"
                  :max="MAX_SUMMARY_DURATION_MS / 1000"
                  step="1"
                  class="form-range"
                  @change="handleAutoAdvanceChange"
                />
              </div>
            </div>

            <div class="d-flex flex-column gap-2">
              <button
                v-if="!isFinalRound"
                type="button"
                class="btn btn-warning btn-lg fw-bold text-dark"
                :disabled="busyAction"
                @click="handleNextRound"
              >
                <span v-if="busyAction" class="spinner-border spinner-border-sm me-2"></span>
                <i v-else class="bi bi-skip-forward-fill me-2"></i>Next Round ({{ roundNumber + 1 }} / {{ totalRounds }})
              </button>
              <button
                type="button"
                class="btn btn-lg fw-bold"
                :class="isFinalRound ? 'btn-warning text-dark' : 'btn-outline-light'"
                :disabled="busyAction"
                @click="handleFinishGame"
              >
                <i class="bi bi-flag-fill me-2"></i>Finish Game
              </button>
            </div>
          </section>
        </div>

        <div class="col-12 col-lg-7">
          <section class="ms-card p-4 h-100">
            <LeaderboardPanel
              :players="roundSummary?.leaderboard ?? topPlayers"
              title="Cumulative Standings"
              show-last-round-points
            />
          </section>
        </div>
      </div>

      <!-- FINISHED -->
      <section v-else-if="status === RoomStatus.Finished" class="ms-card p-4 p-md-5">
        <div class="d-flex justify-content-between align-items-center flex-wrap gap-3 mb-4">
          <div>
            <span class="badge text-bg-warning text-dark mb-2">Game Complete</span>
            <h2 class="h3 fw-bold mb-0">Final Standings ({{ totalRounds }} Rounds)</h2>
          </div>
          <button type="button" class="btn btn-warning fw-bold text-dark px-4" @click="handlePlayAgain">
            <i class="bi bi-arrow-counterclockwise me-2"></i>Play Again
          </button>
        </div>

        <LeaderboardPanel
          :players="finalStandings.length > 0 ? finalStandings : topPlayers"
          title="Final Top 15"
          show-podium
          empty-text="No players scored in this game."
        />
      </section>
    </div>
  </div>
</template>
