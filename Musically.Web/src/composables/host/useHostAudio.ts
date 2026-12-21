import { computed, onScopeDispose, ref, shallowRef, type Ref } from 'vue';
import {
  createHostAudioPlayer,
  enumerateAudioOutputDevices,
  type IHostAudioPlayer,
  supportsHtml5AudioOutputSelection,
} from '@/audio/HostAudioPlayer';
import { gameHubClient } from '@/services/gameHubClient';
import {
  type AudioOutputDeviceOption,
  type HostAudioStatus,
  type MusicProviderType,
  RoomStatus,
} from '@/types/game';

const SYNC_INTERVAL_MS = 2000;
const SUMMARY_FADE_OUT_MS = 700;
const GAME_END_FADE_OUT_MS = 600;

/**
 * Owns Host speaker audio playback, browser gesture unlock/resume, fade transitions,
 * and 2-second drift sync heartbeats back to GameHub.
 */
export function useHostAudio(options: {
  roomCode: Ref<string | null>;
  status: Ref<RoomStatus>;
  currentRoundId: Ref<string | null>;
  elapsedMs: Ref<number>;
  requireHostToken: () => string;
  onError: (message: string) => void;
}) {
  const playbackProvider = ref<MusicProviderType>('local');
  const playbackUri = ref<string | null>(null);
  const startOffsetMs = ref(0);
  const hostLastKnownAudioOffsetMs = ref<number | null>(null);
  const audioUnlocked = ref(false);
  const audioStatus = ref<HostAudioStatus>('idle');
  const needsAudioResume = ref(false);
  const audioErrorMessage = ref<string | null>(null);
  const outputDevices = ref<AudioOutputDeviceOption[]>([]);
  const selectedOutputDeviceId = shallowRef('default');

  const canSelectSpeaker = computed(
    () => playbackProvider.value !== 'spotify' && supportsHtml5AudioOutputSelection(),
  );

  let audioPlayer: IHostAudioPlayer | null = null;
  let audioPlayerProvider: MusicProviderType | null = null;
  let confirmedRoundId: string | null = null;
  let syncTimerId: ReturnType<typeof setInterval> | null = null;

  function getOrCreateAudioPlayer(provider: MusicProviderType = 'local'): IHostAudioPlayer {
    if (audioPlayer && audioPlayerProvider === provider) {
      return audioPlayer;
    }
    audioPlayer?.dispose();
    audioPlayer = createHostAudioPlayer(provider);
    audioPlayerProvider = provider;
    if (
      provider !== 'spotify' &&
      selectedOutputDeviceId.value &&
      selectedOutputDeviceId.value !== 'default'
    ) {
      void audioPlayer.setSinkId?.(selectedOutputDeviceId.value).catch(() => {
        // Keep OS default if previously chosen device is no longer attached.
      });
    }
    return audioPlayer;
  }

  async function refreshOutputDevices(): Promise<void> {
    if (!canSelectSpeaker.value) {
      outputDevices.value = [];
      return;
    }
    outputDevices.value = await enumerateAudioOutputDevices();
  }

  async function setSpeakerDevice(deviceId: string): Promise<void> {
    selectedOutputDeviceId.value = deviceId || 'default';
    if (!canSelectSpeaker.value) {
      return;
    }
    try {
      const player = getOrCreateAudioPlayer(playbackProvider.value);
      await player.setSinkId?.(selectedOutputDeviceId.value);
      audioErrorMessage.value = null;
    } catch (err) {
      audioErrorMessage.value =
        err instanceof Error ? err.message : 'Unable to switch audio output device.';
    }
  }

  function stopSyncInterval(): void {
    if (syncTimerId !== null) {
      clearInterval(syncTimerId);
      syncTimerId = null;
    }
  }

  function startSyncInterval(): void {
    stopSyncInterval();
    syncTimerId = setInterval(() => {
      if (
        options.status.value !== RoomStatus.Playing ||
        !options.roomCode.value ||
        !options.currentRoundId.value ||
        !audioPlayer
      ) {
        return;
      }
      let token: string;
      try {
        token = options.requireHostToken();
      } catch {
        return;
      }
      const currentOffsetMs = audioPlayer.getCurrentElapsedMs();
      hostLastKnownAudioOffsetMs.value = currentOffsetMs;
      void gameHubClient.host
        .syncPlaybackTime(options.roomCode.value, token, options.currentRoundId.value, currentOffsetMs)
        .catch((err) => {
          console.warn('SyncPlaybackTime failed:', err);
        });
    }, SYNC_INTERVAL_MS);
  }

  function handleAudioError(err: Error): void {
    audioStatus.value = 'error';
    audioErrorMessage.value = err.message;
    needsAudioResume.value = true;
  }

  async function confirmTrackPlaying(roundId: string): Promise<void> {
    if (confirmedRoundId === roundId || !options.roomCode.value) {
      return;
    }
    confirmedRoundId = roundId;
    audioUnlocked.value = true;
    audioStatus.value = 'playing';
    needsAudioResume.value = false;
    audioErrorMessage.value = null;

    try {
      await gameHubClient.host.confirmPlaybackStarted(
        options.roomCode.value,
        options.requireHostToken(),
        roundId,
      );
    } catch (err) {
      confirmedRoundId = null;
      options.onError(err instanceof Error ? err.message : 'Failed to confirm playback start.');
    }
  }

  function loadAndPlayTrack(
    roundId: string,
    providerType: MusicProviderType,
    uri: string,
    offsetMs: number,
  ): void {
    playbackProvider.value = providerType;
    playbackUri.value = uri;
    startOffsetMs.value = offsetMs;
    hostLastKnownAudioOffsetMs.value = 0;
    confirmedRoundId = null;
    audioErrorMessage.value = null;
    audioStatus.value = 'loading';

    const player = getOrCreateAudioPlayer(providerType);
    void player
      .loadAndPlay(uri, offsetMs, {
        onPlaying: () => void confirmTrackPlaying(roundId),
        onError: handleAudioError,
      })
      .catch((err) => {
        handleAudioError(
          err instanceof Error ? err : new Error('Audio playback requires user click.'),
        );
      });
  }

  async function unlockFromGesture(): Promise<void> {
    audioErrorMessage.value = null;
    const player = getOrCreateAudioPlayer(playbackProvider.value);
    await player.unlockFromGesture();
    audioUnlocked.value = true;
  }

  async function resumePlayback(onPlayingInPlayState: () => void): Promise<void> {
    if (!options.roomCode.value || !options.currentRoundId.value || !playbackUri.value) {
      return;
    }
    const roundId = options.currentRoundId.value;
    const token = options.requireHostToken();
    audioErrorMessage.value = null;
    const player = getOrCreateAudioPlayer(playbackProvider.value);
    await player.unlockFromGesture();
    audioUnlocked.value = true;

    if (options.status.value === RoomStatus.Buffering) {
      await player.loadAndPlay(playbackUri.value, startOffsetMs.value, {
        onPlaying: () => void confirmTrackPlaying(roundId),
        onError: handleAudioError,
      });
      return;
    }

    const offsetToSeek = hostLastKnownAudioOffsetMs.value ?? options.elapsedMs.value;
    await player.seekAndResume(
      playbackUri.value,
      offsetToSeek,
      {
        onPlaying: () => {
          audioStatus.value = 'playing';
          needsAudioResume.value = false;
          if (options.status.value === RoomStatus.Paused) {
            void gameHubClient.host
              .resumePlayback(
                options.roomCode.value!,
                token,
                roundId,
                player.getCurrentElapsedMs(),
              )
              .catch((err) => {
                options.onError(
                  err instanceof Error ? err.message : 'Failed to resume round playback.',
                );
              });
          } else {
            onPlayingInPlayState();
            startSyncInterval();
          }
        },
        onError: handleAudioError,
      },
      startOffsetMs.value,
    );
  }

  function syncFromPauseEvent(): void {
    stopSyncInterval();
    audioStatus.value = 'paused';
    needsAudioResume.value = true;
    void audioPlayer?.fadeOutToStop(0);
  }

  function syncFromSnapshot(snapshot: {
    status: RoomStatus;
    hostPlaybackProvider: string | null;
    hostPlaybackUri: string | null;
    hostStartOffsetMs: number | null;
    hostLastKnownAudioOffsetMs: number | null;
  }): void {
    if (snapshot.hostPlaybackProvider) {
      playbackProvider.value = snapshot.hostPlaybackProvider;
    }
    playbackUri.value = snapshot.hostPlaybackUri;
    startOffsetMs.value = snapshot.hostStartOffsetMs ?? 0;
    hostLastKnownAudioOffsetMs.value = snapshot.hostLastKnownAudioOffsetMs;

    if (snapshot.status === RoomStatus.Playing) {
      if (audioUnlocked.value && audioStatus.value === 'playing') {
        needsAudioResume.value = false;
        startSyncInterval();
      } else {
        needsAudioResume.value = true;
        audioStatus.value = 'unlock-required';
      }
    } else if (snapshot.status === RoomStatus.Paused) {
      syncFromPauseEvent();
    } else if (snapshot.status === RoomStatus.Buffering) {
      stopSyncInterval();
      if (!audioUnlocked.value || audioStatus.value !== 'playing') {
        needsAudioResume.value = true;
        audioStatus.value = 'unlock-required';
      }
    } else if (
      snapshot.status === RoomStatus.SongSummary ||
      snapshot.status === RoomStatus.RoundSummary
    ) {
      stopSyncInterval();
      needsAudioResume.value = false;
    } else if (snapshot.status === RoomStatus.Finished) {
      stopSyncInterval();
      needsAudioResume.value = false;
      fadeOutOnGameEnd();
    }
  }

  async function fadeOutForNextStep(): Promise<void> {
    if (audioPlayer) {
      audioStatus.value = 'fading';
      await audioPlayer.fadeOutToStop(SUMMARY_FADE_OUT_MS);
    }
  }

  function fadeOutOnGameEnd(): void {
    if (audioPlayer) {
      audioStatus.value = 'fading';
      void audioPlayer.fadeOutToStop(GAME_END_FADE_OUT_MS).finally(() => {
        audioStatus.value = 'stopped';
      });
    } else {
      audioStatus.value = 'stopped';
    }
  }

  function resetAudio(): void {
    stopSyncInterval();
    audioPlayer?.dispose();
    audioPlayer = null;
    audioPlayerProvider = null;
    confirmedRoundId = null;
    audioUnlocked.value = false;
    audioStatus.value = 'idle';
    needsAudioResume.value = false;
    audioErrorMessage.value = null;
  }

  onScopeDispose(resetAudio);

  return {
    playbackProvider,
    audioStatus,
    needsAudioResume,
    audioErrorMessage,
    outputDevices,
    selectedOutputDeviceId,
    canSelectSpeaker,
    refreshOutputDevices,
    setSpeakerDevice,
    startSyncInterval,
    stopSyncInterval,
    loadAndPlayTrack,
    unlockFromGesture,
    resumePlayback,
    syncFromPauseEvent,
    syncFromSnapshot,
    fadeOutForNextStep,
    fadeOutOnGameEnd,
    handleAudioError,
    resetAudio,
  };
}
