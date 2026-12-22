import type { PlayerSummaryDto } from '@/types/game';

export const DEFAULT_REVEAL_INTERVAL_MS = 1500;
export const REVEAL_CHUNK_SIZE = 10;
export const TOP_SOLO_COUNT = 3;

export interface RevealSpeedPreset {
  intervalMs: number;
  label: string;
  description: string;
}

export const REVEAL_SPEED_PRESETS: readonly RevealSpeedPreset[] = [
  { intervalMs: 0, label: 'Instant', description: 'Show the full leaderboard immediately' },
  { intervalMs: 1000, label: 'Fast (1s)', description: 'Advance bottom-up chunks every 1 second' },
  { intervalMs: 1500, label: 'Normal (1.5s)', description: 'Balanced 1.5 second bottom-up cadence' },
  { intervalMs: 2000, label: 'Dramatic (2s)', description: 'Slower 2 second suspense reveal' },
];

export function clampRevealIntervalMs(intervalMs: number | null | undefined): number {
  if (
    intervalMs !== null &&
    intervalMs !== undefined &&
    REVEAL_SPEED_PRESETS.some((p) => p.intervalMs === intervalMs)
  ) {
    return intervalMs;
  }
  return DEFAULT_REVEAL_INTERVAL_MS;
}

export interface RankedPlayerEntry {
  rank: number;
  player: PlayerSummaryDto;
}

export interface RevealChunkStep {
  stepIndex: number;
  startRank: number;
  endRank: number;
  label: string;
  isTopThreeSolo: boolean;
  entries: RankedPlayerEntry[];
}

/**
 * Builds bottom-up chunked scoreboard reveal steps from sorted leaderboard `#1..#N`:
 * - `#4..#10`, then `#11..#20`, `#21..#30`, ... up to `#N`, reversed so the bottom-most
 *   bucket reveals first (e.g. `N = 50`: `#41–#50` -> `#31–#40` -> `#21–#30` -> `#11–#20` -> `#4–#10`;
 *   `N = 51`: `#51` -> `#41–#50` -> ... -> `#4–#10`).
 * - Top 3 revealed one-by-one from `#3` -> `#2` -> `#1`.
 */
export function buildBottomUpRevealSteps(players: readonly PlayerSummaryDto[]): RevealChunkStep[] {
  if (players.length === 0) {
    return [];
  }

  const ranked: RankedPlayerEntry[] = players.map((player, idx) => ({
    rank: idx + 1,
    player,
  }));

  const belowTopThreeChunks: RevealChunkStep[] = [];
  if (ranked.length > TOP_SOLO_COUNT) {
    const groups: RankedPlayerEntry[][] = [];
    groups.push(ranked.slice(TOP_SOLO_COUNT, Math.min(ranked.length, REVEAL_CHUNK_SIZE)));
    for (let idx = REVEAL_CHUNK_SIZE; idx < ranked.length; idx += REVEAL_CHUNK_SIZE) {
      groups.push(ranked.slice(idx, idx + REVEAL_CHUNK_SIZE));
    }

    for (let g = groups.length - 1; g >= 0; g -= 1) {
      const group = groups[g]!;
      const startRank = group[0]!.rank;
      const endRank = group[group.length - 1]!.rank;
      belowTopThreeChunks.push({
        stepIndex: belowTopThreeChunks.length,
        startRank,
        endRank,
        label: startRank === endRank ? `#${startRank}` : `#${startRank}–#${endRank}`,
        isTopThreeSolo: false,
        entries: group,
      });
    }
  }

  const soloLimit = Math.min(TOP_SOLO_COUNT, ranked.length);
  const topThreeSteps: RevealChunkStep[] = [];
  for (let idx = soloLimit - 1; idx >= 0; idx -= 1) {
    const entry = ranked[idx]!;
    topThreeSteps.push({
      stepIndex: belowTopThreeChunks.length + topThreeSteps.length,
      startRank: entry.rank,
      endRank: entry.rank,
      label: `#${entry.rank}`,
      isTopThreeSolo: true,
      entries: [entry],
    });
  }

  return [...belowTopThreeChunks, ...topThreeSteps];
}

/**
 * Computes total number of bottom-up reveal steps for `playerCount` players,
 * matching `ScoreCalculator.ComputeScoreboardRevealStepCount` on the server.
 */
export function computeScoreboardRevealStepCount(playerCount: number): number {
  if (playerCount <= 0) {
    return 0;
  }
  const soloSteps = Math.min(playerCount, TOP_SOLO_COUNT);
  if (playerCount <= TOP_SOLO_COUNT) {
    return soloSteps;
  }
  const firstChunk = 1; // #4..#10
  const aboveTenChunks =
    playerCount > REVEAL_CHUNK_SIZE
      ? Math.ceil((playerCount - REVEAL_CHUNK_SIZE) / REVEAL_CHUNK_SIZE)
      : 0;
  return firstChunk + aboveTenChunks + soloSteps;
}

/**
 * Computes total milliseconds needed for the chunked bottom-up reveal animation to display rank #1
 * (step 1 renders immediately at t = 0; each subsequent step advances after stepIntervalMs).
 */
export function computeScoreboardRevealDurationMs(
  playerCount: number,
  stepIntervalMs = DEFAULT_REVEAL_INTERVAL_MS,
): number {
  if (playerCount <= 1 || stepIntervalMs <= 0) {
    return 0;
  }

  const totalSteps = computeScoreboardRevealStepCount(playerCount);
  return Math.max(0, totalSteps - 1) * stepIntervalMs;
}
