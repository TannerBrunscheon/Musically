import { inject, provide, type InjectionKey, type Ref } from 'vue';
import type { GameHubClient } from '@/services/gameHubClient';
import type {
  AudioOutputDeviceOption,
  HostActiveSongDto,
  HostUpNextSongDto,
  HostAudioStatus,
  LiveSolveFeedEntry,
  MusicProviderType,
  PlayerSummaryDto,
  RoomOptionsDto,
  RoomStatus,
  ScoringMode,
  UpdateRoomOptionsInputDto,
} from '@/types/game';

export type ReadonlyRef<T> = Readonly<Ref<T>>;

/**
 * Typed scoped context shared from `HostView.vue` to host panels: strictly the single
 * `GameHubClient` instance, room credentials, `readonly` reactive room projections, and
 * cross-capability coordinator hooks owned by `useHostGame`.
 */
export interface HostSessionContext {
  hub: GameHubClient;
  roomCode: ReadonlyRef<string | null>;
  hostToken: ReadonlyRef<string | null>;
  displayToken: ReadonlyRef<string | null>;
  requireHostToken: () => string;

  live: {
    status: ReadonlyRef<RoomStatus>;
    gameRoundNumber: ReadonlyRef<number>;
    roundNumber: ReadonlyRef<number>;
    totalRounds: ReadonlyRef<number>;
    songNumber: ReadonlyRef<number>;
    effectiveSongsInRound: ReadonlyRef<number>;
    hasMoreSongsInRound: ReadonlyRef<boolean>;
    isFinalRound: ReadonlyRef<boolean>;
    isSummaryStage: ReadonlyRef<boolean>;
    scoringMode: ReadonlyRef<ScoringMode>;
    currentRoundId: ReadonlyRef<string | null>;
    currentTitleMask: ReadonlyRef<string>;
    currentArtistMask: ReadonlyRef<string>;
    timeRemainingMs: ReadonlyRef<number>;
    progressPercent: ReadonlyRef<number>;
    activePlayerCount: ReadonlyRef<number>;
    topPlayers: ReadonlyRef<readonly Readonly<PlayerSummaryDto>[]>;
  };

  audio: {
    playbackProvider: ReadonlyRef<MusicProviderType>;
    audioStatus: ReadonlyRef<HostAudioStatus>;
    canSelectSpeaker: ReadonlyRef<boolean>;
    outputDevices: ReadonlyRef<readonly Readonly<AudioOutputDeviceOption>[]>;
    selectedOutputDeviceId: ReadonlyRef<string>;
    setSpeakerDevice: (deviceId: string) => Promise<void>;
    refreshOutputDevices: () => Promise<void>;
    unlockFromGesture: () => Promise<void>;
    resumePlayback: (onResumed: () => void) => Promise<void>;
    syncFromPauseEvent: () => void;
    fadeOutForNextStep: () => Promise<void>;
    setAudioErrorMessage: (message: string | null) => void;
    startUiTimer: () => void;
  };

  options: {
    roomOptions: ReadonlyRef<RoomOptionsDto>;
    endSongEarlyEnabled: ReadonlyRef<boolean>;
    autoAdvanceEnabled: ReadonlyRef<boolean>;
    summaryDelaySeconds: ReadonlyRef<number>;
    scoreboardRevealIntervalMs: ReadonlyRef<number>;
    updateRoomOptions: (patch: UpdateRoomOptionsInputDto) => Promise<boolean>;
  };

  summary: {
    hostActiveSong: ReadonlyRef<HostActiveSongDto | null>;
    hostUpNextSong: ReadonlyRef<HostUpNextSongDto | null>;
    liveSolveFeed: ReadonlyRef<readonly Readonly<LiveSolveFeedEntry>[]>;
    scoreboardRevealed: ReadonlyRef<boolean>;
    showJoinQrOverlay: ReadonlyRef<boolean>;
    displayConnectionCount: ReadonlyRef<number>;
    summaryRemainingMs: ReadonlyRef<number>;
    applyScoreboardRevealedLocally: () => void;
    stopSummaryTimer: () => void;
    revealScoreboard: () => Promise<void>;
    toggleJoinQrOverlay: () => Promise<void>;
  };

  scoreboards: {
    roundSummary: ReadonlyRef<
      | {
          readonly roundId: string;
          readonly title: string;
          readonly artist: string;
          readonly albumArtUrl: string | null;
          readonly leaderboard: readonly Readonly<PlayerSummaryDto>[];
        }
      | null
    >;
    primaryBoardTitle: ReadonlyRef<string>;
    secondaryBoardTitle: ReadonlyRef<string>;
    primaryBoardPlayers: ReadonlyRef<PlayerSummaryDto[]>;
    secondaryBoardPlayers: ReadonlyRef<PlayerSummaryDto[]>;
  };

  lobby: {
    lobbyPlayersPage: ReadonlyRef<readonly Readonly<PlayerSummaryDto>[]>;
    lobbyPage: ReadonlyRef<number>;
    lobbyTotalPages: ReadonlyRef<number>;
    loadLobbyPlayersPage: (requestedPage?: number) => Promise<void>;
  };

  stage: {
    stageUrl: ReadonlyRef<string>;
    joinUrl: ReadonlyRef<string>;
    copiedStageLink: ReadonlyRef<boolean>;
    copiedJoinLink: ReadonlyRef<boolean>;
    openStageDisplay: () => Promise<void>;
    copyStageLink: () => Promise<void>;
    copyJoinLink: () => Promise<void>;
    regenerateDisplayLink: () => Promise<void>;
  };

  ui: {
    busyAction: ReadonlyRef<boolean>;
    errorMessage: ReadonlyRef<string | null>;
    setBusyAction: (value: boolean) => void;
    setErrorMessage: (message: string | null) => void;
    playAgain: () => void;
  };
}

export const HOST_SESSION_KEY: InjectionKey<HostSessionContext> = Symbol('HostSessionContext');

export function provideHostSession(context: HostSessionContext): void {
  provide(HOST_SESSION_KEY, context);
}

export function useOptionalHostSession(): HostSessionContext | null {
  return inject(HOST_SESSION_KEY, null);
}

export function injectHostSession(): HostSessionContext {
  const session = inject(HOST_SESSION_KEY, null);
  if (!session) {
    throw new Error('injectHostSession() must be called inside a HostView provider scope.');
  }
  return session;
}
