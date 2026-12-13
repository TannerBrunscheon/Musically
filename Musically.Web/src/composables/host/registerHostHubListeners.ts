import type { Ref } from 'vue';
import type { LiveScoreboardTarget } from '@/composables/useRoomLiveState';
import type { GameHubClient } from '@/services/gameHubClient';
import {
  type HostActiveSongDto,
  type HostAudioStatus,
  type LiveSolveFeedEntry,
  type PlayerSummaryDto,
  type RoomOptionsDto,
  RoomStatus,
  type RoomSyncSnapshotDto,
  type SongContextDto,
  type SummaryDetailsDto,
} from '@/types/game';
import { DEFAULT_ROUND_DURATION_MS } from '@/utils/maskUtils';

export interface HostHubListenerDeps {
  hub: GameHubClient;
  live: {
    roomCode: Ref<string | null>;
    status: Ref<RoomStatus>;
    gameRoundNumber: Ref<number>;
    songNumber: Ref<number>;
    currentRoundId: Ref<string | null>;
    durationMs: Ref<number>;
    activePlayerCount: Ref<number>;
    topPlayers: Ref<PlayerSummaryDto[]>;
    finalStandings: Ref<PlayerSummaryDto[]>;
    reconnecting: Ref<boolean>;
    isSummaryStage: Ref<boolean>;
    applyRoundStarted: (
      roundId: string,
      roundNum: number,
      total: number,
      initialTitleMask: string,
      initialArtistMask: string,
      roundDurationMs: number,
      scoreboards?: LiveScoreboardTarget,
    ) => void;
    applySongContextUpdated: (context: SongContextDto) => void;
    applyRevealCharacters: (
      roundId: string,
      reveals: import('@/types/game').CharRevealDto[],
    ) => void;
    applyRoundPaused: (roundId: string, pausedElapsedMs: number) => boolean;
    applyRoundResumed: (roundId: string, resumedElapsedMs: number) => boolean;
    applyRoundEnded: (
      roundId: string,
      title: string,
      artist: string,
      albumArtUrl: string | null,
      leaderboard: PlayerSummaryDto[],
      scoreboards: LiveScoreboardTarget,
    ) => boolean;
    applyStageSummaryUpdated: (
      summary: SummaryDetailsDto,
      scoreboards: LiveScoreboardTarget,
    ) => void;
    applyGameEnded: (totalRoundsCount: number, finalLeaderboard: PlayerSummaryDto[]) => void;
  };
  audio: {
    needsAudioResume: Ref<boolean>;
    audioStatus: Ref<HostAudioStatus>;
    loadAndPlayTrack: (
      roundId: string,
      providerType: string,
      playbackUri: string,
      startOffsetMs: number,
    ) => void;
    syncFromPauseEvent: () => void;
    startSyncInterval: () => void;
    stopSyncInterval: () => void;
    fadeOutOnGameEnd: () => void;
  };
  lobby: {
    lobbyPage: Ref<number>;
    loadLobbyPlayersPage: (requestedPage?: number) => Promise<void>;
  };
  scoreboards: LiveScoreboardTarget & {
    fetchFullScoreboards: () => Promise<void>;
  };
  summary: {
    hostActiveSong: Ref<HostActiveSongDto | null>;
    liveSolveFeed: Ref<LiveSolveFeedEntry[]>;
    scoreboardRevealed: Ref<boolean>;
    recordSolveNotification: (
      playerId: string,
      displayName: string,
      target: string,
      pointsAwarded: number,
      totalScore: number,
      solveTimeMs: number,
      fullySolved: boolean,
    ) => void;
    applyScoreboardRevealedLocally: () => void;
    startSummaryCountdown: (elapsedMs?: number) => void;
    stopSummaryTimer: () => void;
  };
  roomOptions: {
    autoAdvanceEnabled: Ref<boolean>;
    applyRoomOptions: (options: RoomOptionsDto) => void;
  };
  applySnapshot: (snapshot: RoomSyncSnapshotDto) => void;
  rejoinOrRecoverRoom: (roomCode: string) => Promise<void>;
  startUiTimer: () => void;
  stopUiTimer: () => void;
  stopAllTimers: () => void;
}

/**
 * Attaches Host SignalR handlers and reconnect hooks to `GameHubClient`, returning an array of
 * teardown callbacks owned by the calling `useHostGame` scope.
 */
export function attachHostHubListeners(deps: HostHubListenerDeps): Array<() => void> {
  const unsubscribers: Array<() => void> = [];

  unsubscribers.push(
    deps.hub.setHandlers({
      FullStateSync: (snapshot) => {
        deps.applySnapshot(snapshot);
        if (snapshot.status === RoomStatus.Lobby) {
          void deps.lobby.loadLobbyPlayersPage(deps.lobby.lobbyPage.value);
        }
      },
      RoomRosterUpdated: (count, players) => {
        deps.live.activePlayerCount.value = count;
        deps.live.topPlayers.value = players;
        if (deps.live.status.value === RoomStatus.Lobby) {
          void deps.lobby.loadLobbyPlayersPage(deps.lobby.lobbyPage.value);
        }
      },
      HostSongMetadataUpdated: (song) => {
        if (deps.summary.hostActiveSong.value?.roundId !== song.roundId) {
          deps.summary.liveSolveFeed.value = [];
        }
        deps.summary.hostActiveSong.value = song;
      },
      PlayerSolvedNotification: deps.summary.recordSolveNotification,
      LoadTrack: (roundId, providerType, uri, offsetMs, trackDurationMs) => {
        deps.stopAllTimers();
        deps.live.status.value = RoomStatus.Buffering;
        deps.summary.scoreboardRevealed.value = false;
        deps.live.currentRoundId.value = roundId;
        deps.live.durationMs.value = trackDurationMs || DEFAULT_ROUND_DURATION_MS;
        deps.summary.liveSolveFeed.value = [];
        deps.scoreboards.clearScoreboards();
        deps.audio.loadAndPlayTrack(roundId, providerType, uri, offsetMs);
      },
      RoundStarted: (
        roundId,
        roundNum,
        total,
        initialTitleMask,
        initialArtistMask,
        roundDurationMs,
      ) => {
        deps.live.applyRoundStarted(
          roundId,
          roundNum,
          total,
          initialTitleMask,
          initialArtistMask,
          roundDurationMs,
          deps.scoreboards,
        );
        deps.summary.scoreboardRevealed.value = false;
        deps.audio.needsAudioResume.value = false;
        deps.startUiTimer();
        deps.audio.startSyncInterval();
      },
      SongContextUpdated: deps.live.applySongContextUpdated,
      RevealCharacters: deps.live.applyRevealCharacters,
      RoundPaused: (roundId, pausedElapsedMs) => {
        if (deps.live.applyRoundPaused(roundId, pausedElapsedMs)) {
          deps.stopUiTimer();
          deps.audio.syncFromPauseEvent();
        }
      },
      RoundResumed: (roundId, resumedElapsedMs) => {
        if (deps.live.applyRoundResumed(roundId, resumedElapsedMs)) {
          deps.audio.needsAudioResume.value = false;
          deps.audio.audioStatus.value = 'playing';
          deps.startUiTimer();
          deps.audio.startSyncInterval();
        }
      },
      RoundEnded: (roundId, title, artist, albumArtUrl, leaderboard) => {
        deps.audio.stopSyncInterval();
        deps.stopUiTimer();
        if (
          deps.live.applyRoundEnded(
            roundId,
            title,
            artist,
            albumArtUrl,
            leaderboard,
            deps.scoreboards,
          )
        ) {
          deps.summary.scoreboardRevealed.value = false;
        }
        deps.audio.needsAudioResume.value = false;
        if (deps.summary.scoreboardRevealed.value && deps.roomOptions.autoAdvanceEnabled.value) {
          deps.summary.startSummaryCountdown(0);
        } else {
          deps.summary.stopSummaryTimer();
        }
      },
      StageSummaryUpdated: (details: SummaryDetailsDto) => {
        deps.audio.stopSyncInterval();
        deps.stopUiTimer();
        const isNewSummary =
          deps.live.status.value !== details.status ||
          deps.live.gameRoundNumber.value !== details.gameRoundNumber ||
          deps.live.songNumber.value !== details.songNumber;
        if (isNewSummary) {
          deps.summary.scoreboardRevealed.value = false;
        }
        deps.live.applyStageSummaryUpdated(details, deps.scoreboards);
        deps.audio.needsAudioResume.value = false;
        if (details.status === RoomStatus.Finished) {
          deps.summary.stopSummaryTimer();
          deps.audio.fadeOutOnGameEnd();
        } else if (
          deps.summary.scoreboardRevealed.value &&
          deps.roomOptions.autoAdvanceEnabled.value
        ) {
          deps.summary.startSummaryCountdown(0);
        } else {
          deps.summary.stopSummaryTimer();
        }
        void deps.scoreboards.fetchFullScoreboards();
      },
      StandingsUpdated: (details, updatedTopPlayers) => {
        deps.live.topPlayers.value = updatedTopPlayers;
        if (details) {
          deps.scoreboards.applySummaryDetails(details);
          if (details.status === RoomStatus.Finished) {
            deps.live.finalStandings.value = details.secondaryTop;
          }
        }
        if (deps.live.isSummaryStage.value || deps.live.status.value === RoomStatus.Finished) {
          void deps.scoreboards.fetchFullScoreboards();
        }
      },
      ScoreboardRevealCompleted: deps.summary.applyScoreboardRevealedLocally,
      RoomOptionsUpdated: (updated: RoomOptionsDto) => {
        deps.roomOptions.applyRoomOptions(updated);
      },
      GameEnded: (totalRoundsCount, finalLeaderboard) => {
        deps.stopAllTimers();
        if (deps.live.status.value !== RoomStatus.Finished) {
          deps.summary.scoreboardRevealed.value = false;
        }
        deps.live.applyGameEnded(totalRoundsCount, finalLeaderboard);
        deps.audio.needsAudioResume.value = false;
        void deps.scoreboards.fetchFullScoreboards();
        deps.audio.fadeOutOnGameEnd();
      },
    }),
  );

  unsubscribers.push(
    deps.hub.onReconnecting(() => {
      deps.live.reconnecting.value = true;
    }),
    deps.hub.onClose(() => {
      deps.live.reconnecting.value = false;
    }),
    deps.hub.onReconnected(async () => {
      deps.live.reconnecting.value = false;
      if (deps.live.roomCode.value) {
        await deps.rejoinOrRecoverRoom(deps.live.roomCode.value);
      }
    }),
  );

  return unsubscribers;
}
