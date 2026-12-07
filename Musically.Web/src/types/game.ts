export enum RoomStatus {
  Lobby = 0,
  Buffering = 1,
  Playing = 2,
  Paused = 3,
  RoundSummary = 4,
  Finished = 5,
  SongSummary = 6,
}

export enum ScoringMode {
  Absolute = 0,
  Relative = 1,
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

export interface PlayerSummaryDto {
  playerId: string;
  displayName: string;
  totalScore: number;
  lastRoundPoints: number | null;
  isRegistered: boolean;
}

export interface CreateRoomResultDto {
  roomCode: string;
  hostToken: string;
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
  currentMask?: string | null;
  elapsedMs: number;
  durationMs: number;
  hasSolvedTitle: boolean;
  hasSolvedArtist: boolean;
  hasSolvedCurrentRound: boolean;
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
}

export interface AuthUser {
  userId: string | null;
  displayName: string;
  avatarUrl: string | null;
  isAdmin: boolean;
}

export type AuthMeResponse =
  | { authenticated: false }
  | ({ authenticated: true } & AuthUser);

export interface LogoutResponse {
  loggedOut: boolean;
  endSessionUrl: string | null;
}

export interface UserProfile {
  userId: string;
  email: string | null;
  displayName: string;
  avatarUrl: string | null;
  isAdmin: boolean;
}

export interface UpdateProfileRequest {
  displayName: string;
}

export interface PlayerStats {
  gamesPlayed: number;
  roundsSolved: number;
  totalPoints: number;
  averageSolveTimeMs: number;
}

export interface ClaimGuestRequest {
  playerSessionId: string;
  adoptGuestDisplayName?: boolean;
}

export interface ClaimGuestResponse {
  claimedRooms: number;
  claimedRoundResults: number;
  displayName?: string | null;
}

export type MusicProviderType = 'local' | 'spotify' | (string & {});

export interface MusicProviderInfo {
  providerType: MusicProviderType;
  displayName: string;
  configured: boolean;
  connected: boolean;
}

export interface SpotifyPlaylistSummary {
  id: string;
  name: string;
  trackCount: number;
  imageUrl?: string | null;
  ownerName?: string | null;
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
}
