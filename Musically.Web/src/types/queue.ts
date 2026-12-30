import type { MusicProviderType } from './auth';
import type { ScoringMode } from './rules';
import type { ThemeRevealTiming, ThemeRewardType } from './theme';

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
  songDurationSecondsOverride?: number | null;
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

