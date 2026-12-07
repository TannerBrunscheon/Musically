import type { PlayerSummaryDto } from '@/types/game';

export const DEFAULT_REVEAL_INTERVAL_MS = 1500;
export const REVEAL_CHUNK_SIZE = 5;
export const TOP_SOLO_COUNT = 5;

export interface RankedPlayerEntry {
  rank: number;
  player: PlayerSummaryDto;
}

export interface RevealChunkStep {
  stepIndex: number;
  startRank: number;
  endRank: number;
  label: string;
  isTopFiveSolo: boolean;
  entries: RankedPlayerEntry[];
}

/**
 * Builds bottom-up chunked scoreboard reveal steps from sorted leaderboard `#1..#N`:
 * - `#6..#N` in groups of 5 anchored downward from `#6` so the bottom-most group holds any remainder `< 5`
 *   (e.g. for `N = 23`: `#21–#23` -> `#16–#20` -> `#11–#15` -> `#6–#10`)
 * - Top 5 revealed one-by-one from `#5` up to `#1`
 */
export function buildBottomUpRevealSteps(players: readonly PlayerSummaryDto[]): RevealChunkStep[] {
  if (players.length === 0) {
    return [];
  }

  const ranked: RankedPlayerEntry[] = players.map((player, idx) => ({
    rank: idx + 1,
    player,
  }));

  const belowTopFiveChunks: RevealChunkStep[] = [];
  if (ranked.length > TOP_SOLO_COUNT) {
    const groups: RankedPlayerEntry[][] = [];
    for (let idx = TOP_SOLO_COUNT; idx < ranked.length; idx += REVEAL_CHUNK_SIZE) {
      groups.push(ranked.slice(idx, idx + REVEAL_CHUNK_SIZE));
    }

    for (let g = groups.length - 1; g >= 0; g -= 1) {
      const group = groups[g]!;
      const startRank = group[0]!.rank;
      const endRank = group[group.length - 1]!.rank;
      belowTopFiveChunks.push({
        stepIndex: belowTopFiveChunks.length,
        startRank,
        endRank,
        label: startRank === endRank ? `#${startRank}` : `#${startRank}–#${endRank}`,
        isTopFiveSolo: false,
        entries: group,
      });
    }
  }

  const soloLimit = Math.min(TOP_SOLO_COUNT, ranked.length);
  const topFiveSteps: RevealChunkStep[] = [];
  for (let idx = soloLimit - 1; idx >= 0; idx -= 1) {
    const entry = ranked[idx]!;
    topFiveSteps.push({
      stepIndex: belowTopFiveChunks.length + topFiveSteps.length,
      startRank: entry.rank,
      endRank: entry.rank,
      label: `#${entry.rank}`,
      isTopFiveSolo: true,
      entries: [entry],
    });
  }

  return [...belowTopFiveChunks, ...topFiveSteps];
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

  const chunksBelowTop5 = playerCount > TOP_SOLO_COUNT ? Math.ceil((playerCount - TOP_SOLO_COUNT) / REVEAL_CHUNK_SIZE) : 0;
  const topSteps = Math.min(playerCount, TOP_SOLO_COUNT);
  const totalSteps = chunksBelowTop5 + topSteps;
  return Math.max(0, totalSteps - 1) * stepIntervalMs;
}
