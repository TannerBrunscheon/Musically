import type { ScoringMode, ScoringRulesDto, RevealRulesDto, MatchingRulesDto, PacingRulesDto } from './rules';
import type { RaffleOptionsDto, RaffleTicketDto, RaffleDrawPublicDto } from './raffle';
import type { ThemeRevealTiming, ThemeRewardType, ThemeRulesDto, RoundThemeStateDto } from './theme';
import type { ChatOptionsDto } from './chat';
import type { MusicProviderType } from './auth';

export * from './rules';
export * from './raffle';
export * from './theme';
export * from './chat';
export * from './queue';
export * from './auth';

export enum RoomStatus {
  Lobby = 0,
  Buffering = 1,
  Playing = 2,
  Paused = 3,
  RoundSummary = 4,
  Finished = 5,
  SongSummary = 6,
}


export enum SummaryKind {
  Song = 0,
  Round = 1,
  Game = 2,
}

export enum RevealTarget {
  Title = 0,
  Artist = 1,
}

export interface CharRevealDto {
  index: number;
  char: string;
  target?: RevealTarget | 'Title' | 'Artist' | 'title' | 'artist';
}

export enum CompetitionFormat {
  Solo = 0,
  Teams = 1,
}

export interface MatchEventSettingsDto {
  competitionFormat: CompetitionFormat;
  maxTeamSize: number;
  allowTeamCreationInLobby: boolean;
  requireTeamCode: boolean;
  eventTitle?: string | null;
  requireRegisteredAccount: boolean;
  showTeamMembersOnStage: boolean;
  leagueId?: string | null;
  countsTowardStandings?: boolean;
}

export const DEFAULT_MATCH_EVENT_SETTINGS: MatchEventSettingsDto = {
  competitionFormat: CompetitionFormat.Solo,
  maxTeamSize: 6,
  allowTeamCreationInLobby: true,
  requireTeamCode: false,
  eventTitle: null,
  requireRegisteredAccount: false,
  showTeamMembersOnStage: true,
};

export interface RoomTeamDto {
  teamId: string;
  name: string;
  teamCode: string;
  memberCount: number;
  memberPlayerIds: string[];
}

export interface PlayerSummaryDto {
  playerId: string;
  displayName: string;
  totalScore: number;
  lastSongPoints: number | null;
  isRegistered: boolean;
  isTeam?: boolean;
  teamCode?: string | null;
  teamMembers?: readonly PlayerSummaryDto[] | null;
}

export interface CreateRoomResultDto {
  roomCode: string;
  hostToken: string;
  displayToken?: string | null;
}

export interface ActiveHostRoomDto {
  roomCode: string;
  status: RoomStatus;
  hasLiveConnection: boolean;
}

export interface DisplayTokenResultDto {
  roomCode: string;
  displayToken: string;
}


export interface RoomOptionsDto {
  scoring: ScoringRulesDto;
  reveals: RevealRulesDto;
  matching: MatchingRulesDto;
  pacing: PacingRulesDto;
  autoAdvanceEnabled: boolean;
  summaryDurationMs: number;
  scoreboardRevealIntervalMs: number;
  raffles?: RaffleOptionsDto | null;
  theme?: ThemeRulesDto | null;
  chat?: ChatOptionsDto | null;
}

export interface UpdateRoomOptionsInputDto {
  scoring?: ScoringRulesDto | null;
  reveals?: RevealRulesDto | null;
  matching?: MatchingRulesDto | null;
  pacing?: PacingRulesDto | null;
  autoAdvanceEnabled?: boolean | null;
  summaryDurationMs?: number | null;
  scoreboardRevealIntervalMs?: number | null;
  raffles?: RaffleOptionsDto | null;
  theme?: ThemeRulesDto | null;
  chat?: ChatOptionsDto | null;
}

export interface HostActiveSongDto {
  roundId: string;
  cleanTitle: string;
  rawTitle: string;
  artistName: string;
  albumArtUrl: string | null;
  providerType: MusicProviderType;
  gameRoundNumber: number;
  songNumber: number;
  effectiveSongsInRound: number;
  releaseYear?: number | null;
}

export interface HostUpNextSongDto {
  trackId: string;
  cleanTitle: string;
  artistName: string;
  albumArtUrl: string | null;
  releaseYear?: number | null;
  providerType: MusicProviderType;
  gameRoundNumber: number;
  songNumber: number;
  isNextRound: boolean;
}


export interface AudioOutputDeviceOption {
  deviceId: string;
  label: string;
}

export interface LiveSolveFeedEntry {
  id: string;
  playerId: string;
  displayName: string;
  target: 'title' | 'artist' | string;
  pointsAwarded: number;
  totalScore: number;
  solveTimeMs: number;
  fullySolved: boolean;
}

export interface RoomPlayersPageDto {
  roomCode: string;
  totalCount: number;
  page: number;
  pageSize: number;
  totalPages: number;
  players: PlayerSummaryDto[];
}

export interface RoundConfigInputDto {
  roundNumber: number;
  providerType: MusicProviderType;
  externalPlaylistId: string | null;
  playlistName: string | null;
  songsPerRound: number | null;
  isThemeRound?: boolean;
  secretThemeAnswer?: string | null;
  themeRevealTimingOverride?: ThemeRevealTiming | null;
  themeRewardTypeOverride?: ThemeRewardType | null;
  songDurationSecondsOverride?: number | null;
}

export interface RoomRoundPlanDto {
  gameRoundNumber: number;
  providerType: MusicProviderType;
  externalPlaylistId: string | null;
  playlistName: string | null;
  configuredSongsCount: number;
  effectiveSongsCount: number;
  isCappedToPlaylist: boolean;
  playedSongsCount: number;
  isCompleted: boolean;
  isThemeRound?: boolean;
  secretThemeAnswer?: string | null;
  themeRevealTimingOverride?: ThemeRevealTiming | null;
  themeRewardTypeOverride?: ThemeRewardType | null;
  songDurationSecondsOverride?: number | null;
}

export interface SongContextDto {
  roundId: string;
  gameRoundNumber: number;
  totalGameRounds: number;
  songNumber: number;
  effectiveSongsInRound: number;
  roundPlaylistName: string | null;
  scoringMode: ScoringMode;
}

export interface SummaryDetailsDto {
  roundId: string;
  summaryKind: SummaryKind;
  status: RoomStatus;
  gameRoundNumber: number;
  totalGameRounds: number;
  songNumber: number;
  effectiveSongsInRound: number;
  roundPlaylistName: string | null;
  scoringMode: ScoringMode;
  songTitle: string;
  songArtist: string;
  albumArtUrl: string | null;
  primaryTitle: string;
  secondaryTitle: string;
  totalPlayerCount: number;
  primaryTop: PlayerSummaryDto[];
  secondaryTop: PlayerSummaryDto[];
}

export interface RoomScoreboardsDto {
  roomCode: string;
  summaryKind: SummaryKind;
  gameRoundNumber: number;
  totalGameRounds: number;
  songNumber: number;
  effectiveSongsInRound: number;
  scoringMode: ScoringMode;
  primaryTitle: string;
  secondaryTitle: string;
  primaryLeaderboard: PlayerSummaryDto[];
  secondaryLeaderboard: PlayerSummaryDto[];
}

export interface RoomSyncSnapshotDto {
  roomCode: string;
  status: RoomStatus;
  roundNumber: number;
  totalRounds: number;
  currentRoundId: string | null;
  currentTitleMask: string | null;
  currentArtistMask: string | null;
  elapsedMs: number;
  durationMs: number;
  hasSolvedTitle: boolean;
  hasSolvedArtist: boolean;
  callerTotalScore: number;
  hostPlaybackProvider: string | null;
  hostPlaybackUri: string | null;
  hostStartOffsetMs: number | null;
  hostLastKnownAudioOffsetMs: number | null;
  topPlayers: PlayerSummaryDto[];
  gameRoundNumber?: number;
  songsPerRound?: number;
  songNumber?: number;
  effectiveSongsInRound?: number;
  roundPlaylistName?: string | null;
  scoringMode?: ScoringMode;
  callerRoundScore?: number;
  callerSongScore?: number;
  roundPlans?: RoomRoundPlanDto[] | null;
  summaryDetails?: SummaryDetailsDto | null;
  hostActiveSong?: HostActiveSongDto | null;
  hostUpNextSong?: HostUpNextSongDto | null;
  scoreboardRevealCompleted?: boolean;
  roomOptions?: RoomOptionsDto | null;
  revealedStepIndex?: number;
  totalRevealSteps?: number;
  showJoinQrOverlay?: boolean;
  displayConnectionCount?: number;
  activeRaffleDraw?: RaffleDrawPublicDto | null;
  callerRaffleTickets?: RaffleTicketDto[] | null;
  matchSettings?: MatchEventSettingsDto | null;
  teams?: RoomTeamDto[] | null;
  callerTeamId?: string | null;
  roundTheme?: RoundThemeStateDto | null;
  leagueId?: string | null;
  leagueName?: string | null;
  countsTowardStandings?: boolean;
}


export interface PlayerSolvedNotificationPayload {
  playerId: string;
  displayName: string;
  target: 'title' | 'artist' | string;
  pointsAwarded: number;
  totalScore: number;
  solveTimeMs: number;
  fullySolved: boolean;
}

export interface RoundSummaryInfo {
  roundId: string;
  title: string;
  artist: string;
  albumArtUrl: string | null;
  leaderboard: PlayerSummaryDto[];
}

export interface PartSolveInfo {
  pointsAwarded: number;
  rankInRound: number;
}

export interface PlayerSolveOutcome {
  roundId: string;
  titleSolve: PartSolveInfo | null;
  artistSolve: PartSolveInfo | null;
  pointsAwarded: number;
  totalScore: number;
  rankInRound: number;
  fullySolved: boolean;
}

export interface GuessRejectedFeedback {
  roundId: string;
  reason: string;
  cooldownMs: number;
}

export type HostAudioStatus =
  | 'idle'
  | 'unlock-required'
  | 'loading'
  | 'playing'
  | 'paused'
  | 'fading'
  | 'stopped'
  | 'error';

export interface HostTrackLoadPayload {
  roundId: string;
  providerType: MusicProviderType;
  playbackUri: string;
  startOffsetMs: number;
  durationMs: number;
}

export interface ApiErrorResponse {
  error?: string;
  message?: string;
}

export interface PerRoundSourceConfig {
  providerType: MusicProviderType;
  externalPlaylistId: string;
  songsPerRound?: number;
  songDurationSecondsOverride?: number | null;
}
