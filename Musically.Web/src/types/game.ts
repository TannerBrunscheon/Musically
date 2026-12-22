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

export enum DecayCurve {
  Linear = 0,
  Flat = 1,
  Stepped = 2,
  Exponential = 3,
}

export enum RevealOrder {
  RareFirst = 0,
  CommonFirst = 1,
  Random = 2,
  WordStartsFirst = 3,
  LeftToRight = 4,
}

export enum RevealTargetMode {
  SharedBag = 0,
  SeparateBalancedPools = 1,
  TitleOnly = 2,
  ArtistOnly = 3,
}

export enum ShowWordStructure {
  SpacesAndPunctuation = 0,
  WordLengthsOnly = 1,
  HiddenBoundaries = 2,
}

export enum RequiredTargets {
  TitleAndArtist = 0,
  TitleOnly = 1,
  ArtistOnly = 2,
  TitleOrArtist = 3,
}

export enum TypoTolerance {
  Strict = 0,
  Standard = 1,
  Forgiving = 2,
}

export enum EndSongEarlyMode {
  Off = 0,
  AllSolved = 1,
  PercentSolved = 2,
  FirstNSolvers = 3,
}

export enum GameRulesPreset {
  Custom = 0,
  Classic = 1,
  PartyCasual = 2,
  HardcorePurist = 3,
  SpeedBlitz = 4,
}

export interface ScoringRulesDto {
  scoringMode: ScoringMode;
  maxSongPoints: number;
  minFloorPoints: number;
  titlePointSharePercent: number;
  decayCurve: DecayCurve;
  wrongGuessPenalty: number;
  relativeRoundTargetPoints: number;
}

export interface RevealRulesDto {
  maxRevealPercent: number;
  initialSilenceSeconds: number;
  finalRevealBufferSeconds: number;
  revealOrder: RevealOrder;
  revealTargetMode: RevealTargetMode;
  showWordStructure: ShowWordStructure;
}

export interface MatchingRulesDto {
  requiredTargets: RequiredTargets;
  wrongGuessCooldownMs: number;
  maxGuessesPerSong: number | null;
  typoTolerance: TypoTolerance;
  ignoreLeadingThe: boolean;
  allowAmpersandSwap: boolean;
  requireFeaturedArtist: boolean;
  stripEditionTags: boolean;
}

export interface PacingRulesDto {
  allowPlayerPass: boolean;
  endSongEarlyMode: EndSongEarlyMode;
  endSongEarlyThreshold: number;
  lockRoomAfterStart: boolean;
  hideLiveScoresUntilSummary: boolean;
  showStageSolvers: boolean;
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

export enum RaffleTicketStatus {
  Active = 0,
  WonPendingClaim = 1,
  Claimed = 2,
  HandedOut = 3,
  Voided = 4,
}

export enum RaffleDrawStatus {
  Idle = 0,
  Spinning = 1,
  PendingClaim = 2,
  Claimed = 3,
  HandedOut = 4,
  Voided = 5,
}

export interface RaffleRuleConfigDto {
  ruleKey: string;
  enabled: boolean;
  ticketsAwarded: number;
  suffix?: string | null;
  priority: number;
}

export interface RaffleOptionsDto {
  enabled: boolean;
  rules?: readonly RaffleRuleConfigDto[] | null;
}

export interface RaffleTicketDto {
  ticketNumber: number;
  playerId: string;
  displayName: string;
  ruleKey: string;
  reasonLabel: string;
  gameRoundNumber: number;
  songNumber: number;
  status: RaffleTicketStatus;
  teamId?: string | null;
}

export interface RaffleDrawPublicDto {
  drawId: string;
  status: RaffleDrawStatus;
  eligibleTicketCount: number;
  eligiblePlayerCount: number;
  spinDurationMs: number;
  spinSeed: number;
  winningTicketNumber?: number | null;
  winnerPlayerId?: string | null;
  winnerDisplayName?: string | null;
  winnerReasonLabel?: string | null;
  winnerTeamId?: string | null;
}

export interface RaffleTicketAwardNotificationDto {
  tickets: RaffleTicketDto[];
  totalActiveTickets: number;
  summaryMessage: string;
}

export interface RaffleHostLedgerDto {
  tickets: RaffleTicketDto[];
  excludedPlayerIds: string[];
  excludedTeamIds: string[];
  eligibleTicketCount: number;
  eligiblePlayerCount: number;
  activeDraw: RaffleDrawPublicDto | null;
}

export enum ThemeRevealTiming {
  OnSolve = 0,
  EndOfRound = 1,
  Never = 2,
}

export enum ThemeRewardType {
  BonusPoints = 0,
  RaffleTickets = 1,
}

export interface ThemeRulesDto {
  hidePlaylistNames: boolean;
  defaultRewardType: ThemeRewardType;
  defaultBonusPoints: number;
  defaultRaffleTickets: number;
  revealTiming: ThemeRevealTiming;
  closeThemeGuessesOnSolve: boolean;
}

export const DEFAULT_THEME_RULES: ThemeRulesDto = {
  hidePlaylistNames: true,
  defaultRewardType: ThemeRewardType.BonusPoints,
  defaultBonusPoints: 500,
  defaultRaffleTickets: 1,
  revealTiming: ThemeRevealTiming.EndOfRound,
  closeThemeGuessesOnSolve: true,
};

export interface RoundThemeConfigDto {
  isThemeRound: boolean;
  secretThemeAnswer?: string | null;
  revealTimingOverride?: ThemeRevealTiming | null;
  rewardTypeOverride?: ThemeRewardType | null;
}

export interface ThemeGuessDto {
  guessId: string;
  gameRoundNumber: number;
  songNumber: number;
  playerId: string;
  displayName: string;
  teamId?: string | null;
  teamName?: string | null;
  guessText: string;
  submittedAtUtc: string;
  isWinner: boolean;
  bonusPointsAwarded: number;
  raffleTicketsAwarded: number;
}

export interface RoundThemeStateDto {
  gameRoundNumber: number;
  isThemeRound: boolean;
  guessesOpen: boolean;
  hasAnyWinner: boolean;
  revealedThemeAnswer?: string | null;
  effectiveRevealTiming: ThemeRevealTiming;
  effectiveRewardType: ThemeRewardType;
  effectiveBonusPoints: number;
  effectiveRaffleTickets: number;
  winnerPlayerIds: string[];
  winnerTeamIds: string[];
  canUndoWinners: boolean;
  hasCallerGuessedCurrentSong: boolean;
}

export enum ChatChannel {
  Public = 0,
  DirectToHost = 1,
}

export interface ChatOptionsDto {
  enabled: boolean;
  allowPublicChatDuringActivePlay: boolean;
  globalMute: boolean;
}

export const DEFAULT_CHAT_OPTIONS: ChatOptionsDto = {
  enabled: true,
  allowPublicChatDuringActivePlay: true,
  globalMute: false,
};

export interface RoomChatMessageDto {
  messageId: string;
  channel: ChatChannel;
  senderPlayerId?: string | null;
  senderDisplayName: string;
  isHost: boolean;
  recipientPlayerId?: string | null;
  replyToMessageId?: string | null;
  text: string;
  sentAtUtc: string;
  isResolved: boolean;
}

export interface RoomChatHistoryDto {
  publicMessages: RoomChatMessageDto[];
  directMessages: RoomChatMessageDto[];
  mutedPlayerIds: string[];
  isCallerMuted: boolean;
}

export interface ChatMessageRejectedDto {
  channel: ChatChannel;
  reasonCode: string;
  message: string;
  cooldownMs?: number;
}

export interface RoomChatMuteUpdatedDto {
  playerId: string;
  isMuted: boolean;
}

export interface ChatSendOutcomeDto {
  accepted: boolean;
  message?: RoomChatMessageDto | null;
  rejection?: ChatMessageRejectedDto | null;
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

export type QueuedSongSlotStatus = 'played' | 'playing' | 'upcoming';

export interface QueuedSongSlotDto {
  songNumber: number;
  trackId: string;
  cleanTitle: string;
  artistName: string;
  albumArtUrl: string | null;
  status: QueuedSongSlotStatus;
}

export interface RoundQueueGroupDto {
  gameRoundNumber: number;
  providerType: MusicProviderType;
  externalPlaylistId: string | null;
  playlistName: string | null;
  configuredSongsCount: number;
  effectiveSongsCount: number;
  isCappedToPlaylist: boolean;
  isStarted: boolean;
  isCompleted: boolean;
  songs: QueuedSongSlotDto[];
  remainingPoolTracksCount: number;
  isThemeRound?: boolean;
  secretThemeAnswer?: string | null;
  themeRevealTimingOverride?: ThemeRevealTiming | null;
  themeRewardTypeOverride?: ThemeRewardType | null;
}

export interface RoomQueueDto {
  roomCode: string;
  currentGameRoundNumber: number;
  currentSongNumber: number;
  rounds: RoundQueueGroupDto[];
}

export interface PlaylistTrackOptionDto {
  trackId: string;
  cleanTitle: string;
  artistName: string;
  albumArtUrl: string | null;
  alreadyQueuedInRound: boolean;
}

export interface ModerationPlayerDto {
  playerId: string;
  displayName: string;
  isRegistered: boolean;
  isConnected: boolean;
  currentSongScore: number;
  currentRoundScore: number;
  totalScore: number;
  hasSolvedTitle: boolean;
  hasSolvedArtist: boolean;
  roundScores: Record<string, number>;
}

export interface ModerationRosterPageDto {
  roomCode: string;
  currentGameRoundNumber: number;
  scoringMode: ScoringMode;
  totalCount: number;
  page: number;
  pageSize: number;
  totalPages: number;
  players: ModerationPlayerDto[];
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
  matchWins?: number;
  firstPlaceFinishes?: number;
  avgPointsPerGuessedSong?: number;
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
  songsPerRound?: number;
}
