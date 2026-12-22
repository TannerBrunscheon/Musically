import {
  HttpTransportType,
  HubConnection,
  HubConnectionBuilder,
  LogLevel,
} from '@microsoft/signalr';
import type {
  CharRevealDto,
  ChatMessageRejectedDto,
  HostActiveSongDto,
  HostUpNextSongDto,
  MatchEventSettingsDto,
  PlayerSummaryDto,
  RaffleDrawPublicDto,
  RaffleHostLedgerDto,
  RaffleTicketAwardNotificationDto,
  RoomChatMessageDto,
  RoomChatMuteUpdatedDto,
  RoomOptionsDto,
  RoomQueueDto,
  RoomSyncSnapshotDto,
  RoomTeamDto,
  RoundThemeStateDto,
  SongContextDto,
  SummaryDetailsDto,
  ThemeGuessDto,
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
  HostThemeGuessesUpdated: (gameRoundNumber: number, guesses: ThemeGuessDto[]) => void;
  HostUpNextUpdated: (song: HostUpNextSongDto | null) => void;
  RaffleHostLedgerUpdated: (ledger: RaffleHostLedgerDto) => void;
  RaffleDrawUpdated: (draw: RaffleDrawPublicDto | null) => void;
  RoundThemeUpdated: (theme: RoundThemeStateDto | null) => void;
  RaffleTicketsAwarded: (award: RaffleTicketAwardNotificationDto) => void;
  MatchSettingsUpdated: (settings: MatchEventSettingsDto) => void;
  RoomTeamsUpdated: (teams: RoomTeamDto[]) => void;
  RoomQueueUpdated: (queue: RoomQueueDto) => void;
  DisplayConnectionCountUpdated: (displayConnectionCount: number) => void;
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
  StageSummaryUpdated: (summary: SummaryDetailsDto) => void;
  StandingsUpdated: (
    summary: SummaryDetailsDto | null,
    topPlayers: PlayerSummaryDto[],
  ) => void;
  ScoreboardStepUpdated: (revealedStepIndex: number, totalRevealSteps: number) => void;
  ScoreboardRevealCompleted: () => void;
  StageJoinQrOverlayUpdated: (showJoinQrOverlay: boolean) => void;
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
  RoomChatMessageReceived: (message: RoomChatMessageDto) => void;
  DirectChatMessageReceived: (message: RoomChatMessageDto) => void;
  DirectChatMessageResolved: (messageId: string, isResolved: boolean) => void;
  ChatMessageRejected: (rejection: ChatMessageRejectedDto) => void;
  RoomChatMuteUpdated: (mute: RoomChatMuteUpdatedDto) => void;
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
  'HostThemeGuessesUpdated',
  'HostUpNextUpdated',
  'RaffleHostLedgerUpdated',
  'RaffleDrawUpdated',
  'RoundThemeUpdated',
  'RaffleTicketsAwarded',
  'MatchSettingsUpdated',
  'RoomTeamsUpdated',
  'RoomQueueUpdated',
  'DisplayConnectionCountUpdated',
  'RoundStarted',
  'SongContextUpdated',
  'RevealCharacters',
  'RoundPaused',
  'RoundResumed',
  'StageSummaryUpdated',
  'StandingsUpdated',
  'ScoreboardStepUpdated',
  'ScoreboardRevealCompleted',
  'StageJoinQrOverlayUpdated',
  'RoomOptionsUpdated',
  'GameEnded',
  'GuessAccepted',
  'GuessRejected',
  'FullStateSync',
  'KickedFromRoom',
  'DisplayTokenRevoked',
  'RoomChatMessageReceived',
  'DirectChatMessageReceived',
  'DirectChatMessageResolved',
  'ChatMessageRejected',
  'RoomChatMuteUpdated',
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
