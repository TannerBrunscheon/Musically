export const STAGE_BEAT_METER_BLOCKS = 30;
export const STAGE_URGENT_THRESHOLD_MS = 10_000;
export const STAGE_MIN_COLS = 8;

/**
 * Splits a masked string into at most 2 balanced lines at word boundaries when it exceeds
 * `maxCharsPerLine`, so Stage TV boards never reflow unpredictably on viewport resize.
 */
export function splitBalancedStageLines(mask: string, maxCharsPerLine = 18): string[] {
  const words = mask.trim().split(/\s+/).filter(Boolean);
  if (words.length === 0) {
    return [];
  }

  const singleLine = words.join(' ');
  if (words.length <= 1 || singleLine.length <= maxCharsPerLine) {
    return [singleLine];
  }

  let bestSplit = 1;
  let bestMaxLen = Number.POSITIVE_INFINITY;
  let bestDiff = Number.POSITIVE_INFINITY;

  for (let i = 1; i < words.length; i += 1) {
    const leftLen = words.slice(0, i).join(' ').length;
    const rightLen = words.slice(i).join(' ').length;
    const maxLen = Math.max(leftLen, rightLen);
    const diff = Math.abs(leftLen - rightLen);

    if (maxLen < bestMaxLen || (maxLen === bestMaxLen && diff < bestDiff)) {
      bestMaxLen = maxLen;
      bestDiff = diff;
      bestSplit = i;
    }
  }

  return [words.slice(0, bestSplit).join(' '), words.slice(bestSplit).join(' ')];
}

/**
 * Computes the effective column width of a single Stage TV line using letter count plus
 * weighted inter-word and intra-word gaps.
 */
export function computeEffectiveCols(line: string): number {
  const words = line.trim().split(/\s+/).filter(Boolean);
  const letters = words.reduce((acc, w) => acc + w.length, 0);
  const wordGaps = Math.max(0, words.length - 1) * 0.65;
  const letterGaps = Math.max(0, letters - words.length) * 0.14;
  return Math.max(STAGE_MIN_COLS, letters + wordGaps + letterGaps);
}

/**
 * Splits both Title and Artist masks and returns a single shared `--cols` value so both boards
 * render identical tile dimensions on Stage TV.
 */
export function computeSharedStageCols(
  titleMask: string,
  artistMask: string,
  maxCharsPerLine = 18,
): { titleLines: string[]; artistLines: string[]; cols: number } {
  const titleLines = splitBalancedStageLines(titleMask, maxCharsPerLine);
  const artistLines = splitBalancedStageLines(artistMask, maxCharsPerLine);
  const allLines = [...titleLines, ...artistLines];
  const cols =
    allLines.length === 0
      ? STAGE_MIN_COLS
      : Math.max(STAGE_MIN_COLS, ...allLines.map((line) => computeEffectiveCols(line)));

  return { titleLines, artistLines, cols };
}

/**
 * Computes the left-to-right Beat Meter block count and urgency state for the Stage TV
 * Bottom-Center Straddle Pill Timer.
 */
export function computeBeatMeterState(
  remainingMs: number,
  durationMs: number,
  totalBlocks = STAGE_BEAT_METER_BLOCKS,
): { litBlocks: number; isUrgent: boolean } {
  const safeDuration = Math.max(1, Number.isFinite(durationMs) ? durationMs : 1);
  const safeRemaining = Math.max(0, Number.isFinite(remainingMs) ? remainingMs : 0);
  const frac = Math.max(0, Math.min(1, safeRemaining / safeDuration));
  const litBlocks = safeRemaining <= 0 ? 0 : Math.min(totalBlocks, Math.ceil(frac * totalBlocks));
  const isUrgent = safeRemaining <= STAGE_URGENT_THRESHOLD_MS;

  return { litBlocks, isUrgent };
}
