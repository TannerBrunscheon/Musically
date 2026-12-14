import { type CharRevealDto, type PlayerSummaryDto, RevealTarget, RoomStatus } from '@/types/game';
import {
  GameTapeEventKind,
  type GameTapeEventDto,
  type GameTapeReplayDto,
  type GameTapeRoundDto,
  type ReplayFeedEntry,
  type ReplayFrameState,
  type ReplayTimelineMarker,
  type ReplayTimelineSegment,
} from '@/types/replay';
import { applyRevealsToDualMasks, formatDurationMs } from '@/utils/maskUtils';

const MAX_FEED_ENTRIES = 60;

export function clampPlayheadMs(playheadMs: number, totalDurationMs: number): number {
  const safeTotal = Number.isFinite(totalDurationMs) ? Math.max(0, Math.floor(totalDurationMs)) : 0;
  if (!Number.isFinite(playheadMs) || playheadMs <= 0) {
    return 0;
  }

  return Math.min(safeTotal, Math.floor(playheadMs));
}

export function deriveReplayFrame(
  replay: GameTapeReplayDto,
  requestedPlayheadMs: number,
): ReplayFrameState {
  const playheadMs = clampPlayheadMs(requestedPlayheadMs, replay.totalReplayDurationMs);
  const activeRound = resolveActiveRound(replay.rounds, playheadMs);

  let titleMask = activeRound?.initialTitleMask ?? '';
  let artistMask = activeRound?.initialArtistMask ?? '';
  let isPaused = false;
  let isRoundCompleted = false;
  let songElapsedMs = 0;
  let leaderboard: PlayerSummaryDto[] = initializePreGameRoster(replay.finalLeaderboard);
  const revealsForRound: CharRevealDto[] = [];
  const feed: ReplayFeedEntry[] = [];

  for (const evt of replay.events) {
    if (evt.replayOffsetMs > playheadMs) {
      break;
    }

    if (evt.leaderboard && evt.leaderboard.length > 0) {
      leaderboard = evt.leaderboard;
    }

    if (activeRound && evt.roundId === activeRound.roundId) {
      if (evt.kind === GameTapeEventKind.CharRevealed && evt.reveal) {
        revealsForRound.push(evt.reveal);
      } else if (evt.kind === GameTapeEventKind.PlaybackStarted) {
        isPaused = false;
        songElapsedMs = evt.songElapsedMs ?? 0;
      } else if (evt.kind === GameTapeEventKind.PlaybackPaused) {
        isPaused = true;
        songElapsedMs = evt.songElapsedMs ?? songElapsedMs;
      } else if (evt.kind === GameTapeEventKind.PlaybackResumed) {
        isPaused = false;
        songElapsedMs = evt.songElapsedMs ?? songElapsedMs;
      } else if (evt.kind === GameTapeEventKind.PlaybackDriftAdjusted) {
        songElapsedMs = evt.songElapsedMs ?? songElapsedMs;
      } else if (evt.kind === GameTapeEventKind.RoundCompleted) {
        isPaused = false;
        isRoundCompleted = true;
        songElapsedMs = evt.songElapsedMs ?? activeRound.durationMs;
      }
    }

    const feedEntry = toFeedEntry(evt);
    if (feedEntry) {
      feed.push(feedEntry);
    }
  }

  if (activeRound && !isPaused && !isRoundCompleted && activeRound.playbackStartedAtUtc) {
    songElapsedMs = computeInterpolatedSongElapsed(replay.events, activeRound, playheadMs, songElapsedMs);
  }

  if (revealsForRound.length > 0) {
    const applied = applyRevealsToDualMasks(titleMask, artistMask, revealsForRound);
    titleMask = applied.titleMask;
    artistMask = applied.artistMask;
  }

  if (playheadMs >= replay.totalReplayDurationMs && replay.finalLeaderboard.length > 0) {
    leaderboard = replay.finalLeaderboard;
  }

  return {
    playheadMs,
    activeRound,
    titleMask,
    artistMask,
    isPaused,
    isRoundCompleted,
    songElapsedMs,
    leaderboard,
    feed: feed.reverse().slice(0, MAX_FEED_ENTRIES),
  };
}

export function countPlayedRounds(replay: Pick<GameTapeReplayDto, 'rounds'>): number {
  const played = new Set<number>();
  for (const round of replay.rounds) {
    if (round.gameRoundNumber > 0) {
      played.add(round.gameRoundNumber);
    }
  }

  return played.size;
}

export function buildReplaySegments(replay: GameTapeReplayDto): ReplayTimelineSegment[] {
  const total = Math.max(1, replay.totalReplayDurationMs);
  const segments: ReplayTimelineSegment[] = [];
  let cursor = 0;

  for (let i = 0; i < replay.rounds.length; i++) {
    const round = replay.rounds[i];
    const start = Math.min(total, Math.max(cursor, round.startReplayOffsetMs));
    const end = Math.min(total, Math.max(start, round.endReplayOffsetMs));

    if (start > cursor) {
      segments.push({
        id: `gap-${i}-${cursor}`,
        kind: 'intermission',
        label: cursor === 0 ? 'Lobby' : 'Break',
        startMs: cursor,
        endMs: start,
        leftPercent: (cursor / total) * 100,
        widthPercent: ((start - cursor) / total) * 100,
        colorVariant: 0,
      });
    }

    segments.push({
      id: `song-${round.roundId}`,
      kind: 'song',
      roundId: round.roundId,
      label: `R${round.gameRoundNumber}·S${round.songNumber}`,
      startMs: start,
      endMs: end,
      leftPercent: (start / total) * 100,
      widthPercent: Math.max(1.5, ((end - start) / total) * 100),
      colorVariant: (round.gameRoundNumber - 1 + i) % 4,
    });

    cursor = end;
  }

  if (cursor < total) {
    segments.push({
      id: `gap-end-${cursor}`,
      kind: 'intermission',
      label: replay.rounds.length === 0 ? 'Lobby' : 'Wrap-up',
      startMs: cursor,
      endMs: total,
      leftPercent: (cursor / total) * 100,
      widthPercent: ((total - cursor) / total) * 100,
      colorVariant: 0,
    });
  }

  return segments;
}

export function buildReplayMarkers(replay: GameTapeReplayDto): ReplayTimelineMarker[] {
  const total = Math.max(1, replay.totalReplayDurationMs);
  const markers: ReplayTimelineMarker[] = [];

  for (const evt of replay.events) {
    const percent = Math.min(100, Math.max(0, (evt.replayOffsetMs / total) * 100));
    if (evt.kind === GameTapeEventKind.RoundCompleted) {
      const isRoundEnd =
        evt.nextStatus === RoomStatus.RoundSummary || evt.nextStatus === RoomStatus.Finished;
      markers.push({
        sequence: evt.sequence,
        replayOffsetMs: evt.replayOffsetMs,
        percent,
        kind: isRoundEnd ? 'round_end' : 'song_end',
        label: isRoundEnd
          ? `Round ${evt.gameRoundNumber ?? 1} End`
          : `R${evt.gameRoundNumber ?? 1}·S${evt.songNumber ?? 1} End`,
      });
    } else if (evt.kind === GameTapeEventKind.GameFinished) {
      markers.push({
        sequence: evt.sequence,
        replayOffsetMs: evt.replayOffsetMs,
        percent,
        kind: 'finish',
        label: 'Game Complete',
      });
    }
  }

  return markers;
}

function resolveActiveRound(
  rounds: readonly GameTapeRoundDto[],
  playheadMs: number,
): GameTapeRoundDto | null {
  if (rounds.length === 0) {
    return null;
  }

  let selected: GameTapeRoundDto = rounds[0];
  for (const round of rounds) {
    if (round.startReplayOffsetMs <= playheadMs) {
      selected = round;
    } else {
      break;
    }
  }

  return selected;
}

function initializePreGameRoster(finalLeaderboard: readonly PlayerSummaryDto[]): PlayerSummaryDto[] {
  return finalLeaderboard.map((player) => ({
    ...player,
    totalScore: 0,
    lastRoundPoints: null,
  }));
}

function computeInterpolatedSongElapsed(
  events: readonly GameTapeEventDto[],
  activeRound: GameTapeRoundDto,
  playheadMs: number,
  lastKnownElapsedMs: number,
): number {
  let anchorReplayMs = activeRound.startReplayOffsetMs;
  let anchorSongMs = lastKnownElapsedMs;

  for (const evt of events) {
    if (evt.replayOffsetMs > playheadMs) {
      break;
    }

    if (evt.roundId !== activeRound.roundId) {
      continue;
    }

    if (
      evt.kind === GameTapeEventKind.PlaybackStarted ||
      evt.kind === GameTapeEventKind.PlaybackResumed ||
      evt.kind === GameTapeEventKind.PlaybackDriftAdjusted
    ) {
      anchorReplayMs = evt.replayOffsetMs;
      anchorSongMs = evt.songElapsedMs ?? anchorSongMs;
    }
  }

  const delta = Math.max(0, playheadMs - anchorReplayMs);
  return Math.min(activeRound.durationMs, anchorSongMs + delta);
}

function toFeedEntry(evt: GameTapeEventDto): ReplayFeedEntry | null {
  if (evt.kind === GameTapeEventKind.PartSolved) {
    const targetLabel = evt.solveTarget === RevealTarget.Artist ? 'Artist' : 'Title';
    const solveSec =
      typeof evt.solveTimeMs === 'number' ? ` · ${(evt.solveTimeMs / 1000).toFixed(1)}s` : '';
    return {
      sequence: evt.sequence,
      replayOffsetMs: evt.replayOffsetMs,
      kind: evt.kind,
      headline: evt.playerDisplayName || 'Player',
      detail: `Solved ${targetLabel}${solveSec}`,
      badgeText: typeof evt.pointsAwarded === 'number' ? `+${evt.pointsAwarded}` : undefined,
      tone: 'success',
    };
  }

  if (evt.kind === GameTapeEventKind.ScoreAdjusted) {
    const delta = evt.pointsAwarded ?? 0;
    const prefix = delta >= 0 ? `+${delta}` : `${delta}`;
    return {
      sequence: evt.sequence,
      replayOffsetMs: evt.replayOffsetMs,
      kind: evt.kind,
      headline: evt.playerDisplayName || 'Player',
      detail: evt.reason ? `Score adjusted (${evt.reason})` : 'Host score adjustment',
      badgeText: prefix,
      tone: 'warning',
    };
  }

  if (evt.kind === GameTapeEventKind.PlayerKicked) {
    return {
      sequence: evt.sequence,
      replayOffsetMs: evt.replayOffsetMs,
      kind: evt.kind,
      headline: evt.playerDisplayName || 'Player',
      detail: evt.reason ? `Removed (${evt.reason})` : 'Removed from room',
      tone: 'danger',
    };
  }

  if (evt.kind === GameTapeEventKind.RoundStarted) {
    return {
      sequence: evt.sequence,
      replayOffsetMs: evt.replayOffsetMs,
      kind: evt.kind,
      headline: `Round ${evt.gameRoundNumber ?? 1} · Song ${evt.songNumber ?? 1}`,
      detail: `Track loaded at ${formatDurationMs(evt.replayOffsetMs)}`,
      tone: 'info',
    };
  }

  if (evt.kind === GameTapeEventKind.RoundCompleted) {
    return {
      sequence: evt.sequence,
      replayOffsetMs: evt.replayOffsetMs,
      kind: evt.kind,
      headline: `Round ${evt.gameRoundNumber ?? 1} · Song ${evt.songNumber ?? 1} Complete`,
      detail: 'Reveal & scoring finalized',
      tone: 'neutral',
    };
  }

  if (evt.kind === GameTapeEventKind.GameFinished) {
    return {
      sequence: evt.sequence,
      replayOffsetMs: evt.replayOffsetMs,
      kind: evt.kind,
      headline: 'Game Complete',
      detail: 'Final podium locked',
      tone: 'warning',
    };
  }

  return null;
}
