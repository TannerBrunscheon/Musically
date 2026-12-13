import {
  HttpTransportType,
  HubConnection,
  HubConnectionBuilder,
  LogLevel,
} from '@microsoft/signalr';
import type {
  CharRevealDto,
  HostActiveSongDto,
  PlayerSummaryDto,
  RoomOptionsDto,
  RoomQueueDto,
  RoomSyncSnapshotDto,
  SongContextDto,
  SummaryDetailsDto,
} from '@/types/game';

export const GAME_HUB_URL = '/hubs/game';
export const GAME_HUB_RECONNECT_DELAYS_MS = [0, 1000, 2000, 5000, 10000];

export interface GameClientEvents {
  LoadTrack: (
    roundId: string,
    providerType: string,
    playbackUri: string,
    startOffsetMs: number,
    durationMs: number,
  ) => void;
  PlayerSolvedNotification: (
    playerId: string,
    displayName: string,
    target: string,
    pointsAwarded: number,
    totalScore: number,
    solveTimeMs: number,
    fullySolved: boolean,
  ) => void;
  RoomRosterUpdated: (activePlayerCount: number, topPlayers: PlayerSummaryDto[]) => void;
  HostSongMetadataUpdated: (song: HostActiveSongDto) => void;
  RoomQueueUpdated: (queue: RoomQueueDto) => void;
  RoundStarted: (
    roundId: string,
    roundNumber: number,
    totalRounds: number,
    initialTitleMask: string,
    initialArtistMask: string,
    durationMs: number,
  ) => void;
  SongContextUpdated: (context: SongContextDto) => void;
  RevealCharacters: (roundId: string, reveals: CharRevealDto[]) => void;
  RoundPaused: (roundId: string, elapsedMs: number) => void;
  RoundResumed: (roundId: string, elapsedMs: number) => void;
  RoundEnded: (
    roundId: string,
    title: string,
    artist: string,
    albumArtUrl: string | null,
    leaderboard: PlayerSummaryDto[],
  ) => void;
  StageSummaryUpdated: (summary: SummaryDetailsDto) => void;
  StandingsUpdated: (
    summary: SummaryDetailsDto | null,
    topPlayers: PlayerSummaryDto[],
  ) => void;
  ScoreboardRevealCompleted: () => void;
  RoomOptionsUpdated: (options: RoomOptionsDto) => void;
  GameEnded: (totalRounds: number, finalLeaderboard: PlayerSummaryDto[]) => void;
  GuessAccepted: (
    roundId: string,
    target: string,
    pointsAwarded: number,
    totalScore: number,
    rankInRound: number,
    fullySolved: boolean,
  ) => void;
  GuessRejected: (roundId: string, reason: string, cooldownMs: number) => void;
  FullStateSync: (snapshot: RoomSyncSnapshotDto) => void;
  KickedFromRoom: (roomCode: string, reason: string) => void;
  DisplayTokenRevoked: (roomCode: string) => void;
}

export type GameClientEventName = keyof GameClientEvents;
export type ReconnectedCallback = (connectionId?: string) => Promise<void> | void;
export type ReconnectingCallback = (error?: Error) => void;
export type ClosedCallback = (error?: Error) => void;

export type HubInvokeFn = <T = void>(methodName: string, ...args: unknown[]) => Promise<T>;

export const SERVER_EVENT_NAMES: readonly GameClientEventName[] = [
  'LoadTrack',
  'PlayerSolvedNotification',
  'RoomRosterUpdated',
  'HostSongMetadataUpdated',
  'RoomQueueUpdated',
  'RoundStarted',
  'SongContextUpdated',
  'RevealCharacters',
  'RoundPaused',
  'RoundResumed',
  'RoundEnded',
  'StageSummaryUpdated',
  'StandingsUpdated',
  'ScoreboardRevealCompleted',
  'RoomOptionsUpdated',
  'GameEnded',
  'GuessAccepted',
  'GuessRejected',
  'FullStateSync',
  'KickedFromRoom',
  'DisplayTokenRevoked',
];

export function createPinnedGameHubConnection(): HubConnection {
  return new HubConnectionBuilder()
    .withUrl(GAME_HUB_URL, {
      skipNegotiation: true,
      transport: HttpTransportType.WebSockets,
    })
    .withAutomaticReconnect([...GAME_HUB_RECONNECT_DELAYS_MS])
    .configureLogging(LogLevel.Information)
    .build();
}
