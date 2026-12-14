import type { CharRevealDto, PlayerSummaryDto, RevealTarget, RoomStatus, ScoringMode } from './game';

export enum GameTapeEventKind {
  RoundStarted = 0,
  PlaybackStarted = 1,
  CharRevealed = 2,
  PartSolved = 3,
  PlaybackPaused = 4,
  PlaybackResumed = 5,
  PlaybackDriftAdjusted = 6,
  ScoreAdjusted = 7,
  PlayerKicked = 8,
  RoundCompleted = 9,
  GameFinished = 10,
}

export interface GameTapeEventDto {
  sequence: number;
  replayOffsetMs: number;
  occurredAtUtc: string;
  kind: GameTapeEventKind;
  roundId?: string | null;
  gameRoundNumber?: number | null;
  songNumber?: number | null;
  songElapsedMs?: number | null;
  reveal?: CharRevealDto | null;
  playerId?: string | null;
  playerDisplayName?: string | null;
  solveTarget?: RevealTarget | null;
  solveTimeMs?: number | null;
  pointsAwarded?: number | null;
  rankInRound?: number | null;
  nextStatus?: RoomStatus | null;
  reason?: string | null;
  leaderboard?: PlayerSummaryDto[] | null;
}

export interface GameTapeRoundDto {
  roundId: string;
  roundNumber: number;
  gameRoundNumber: number;
  songNumber: number;
  cleanTitle: string;
  artistName: string;
  albumArtUrl: string | null;
  durationMs: number;
  initialTitleMask: string;
  initialArtistMask: string;
  startedAtUtc: string;
  playbackStartedAtUtc: string | null;
  endedAtUtc: string | null;
  startReplayOffsetMs: number;
  endReplayOffsetMs: number;
  endOfRoundLeaderboard: PlayerSummaryDto[];
}

export interface GameTapeReplayDto {
  roomCode: string;
  status: RoomStatus;
  scoringMode: ScoringMode;
  totalGameRounds: number;
  playedSongsCount: number;
  totalReplayDurationMs: number;
  createdAtUtc: string;
  finishedAtUtc: string | null;
  finalLeaderboard: PlayerSummaryDto[];
  rounds: GameTapeRoundDto[];
  events: GameTapeEventDto[];
}

export type ReplaySpeedMultiplier = 1 | 2 | 4;

export interface ReplayFeedEntry {
  sequence: number;
  replayOffsetMs: number;
  kind: GameTapeEventKind;
  headline: string;
  detail: string;
  badgeText?: string;
  tone: 'success' | 'warning' | 'danger' | 'info' | 'neutral';
}

export interface ReplayTimelineMarker {
  sequence: number;
  replayOffsetMs: number;
  percent: number;
  kind: 'song_end' | 'round_end' | 'finish';
  label: string;
}

export interface ReplayTimelineSegment {
  id: string;
  kind: 'song' | 'intermission';
  roundId?: string;
  label: string;
  startMs: number;
  endMs: number;
  leftPercent: number;
  widthPercent: number;
  colorVariant: number;
}

export interface ReplayFrameState {
  playheadMs: number;
  activeRound: GameTapeRoundDto | null;
  titleMask: string;
  artistMask: string;
  isPaused: boolean;
  isRoundCompleted: boolean;
  songElapsedMs: number;
  leaderboard: PlayerSummaryDto[];
  feed: ReplayFeedEntry[];
}
