import { RevealTarget, type CharRevealDto } from '@/types/game';

export const MIN_TOTAL_ROUNDS = 5;
export const MAX_TOTAL_ROUNDS = 20;
export const DEFAULT_TOTAL_ROUNDS = 10;

export const DEFAULT_ROUND_DURATION_MS = 60000;
export const MIN_SUMMARY_DURATION_MS = 3000;
export const MAX_SUMMARY_DURATION_MS = 30000;
export const DEFAULT_SUMMARY_DURATION_MS = 10000;

/**
 * Applies incremental `CharRevealDto` deltas to a UTF-16 masked string.
 * Out-of-bounds indices are ignored safely.
 */
export function applyRevealsToMask(mask: string, reveals: readonly CharRevealDto[]): string {
  if (!mask || reveals.length === 0) {
    return mask;
  }

  const chars = mask.split('');
  for (const reveal of reveals) {
    if (reveal.index >= 0 && reveal.index < chars.length && reveal.char.length > 0) {
      chars[reveal.index] = reveal.char.charAt(0);
    }
  }

  return chars.join('');
}

/**
 * Splits a mixed `RevealCharacters` delta batch by target (title vs artist) and applies each to its mask.
 */
export function applyRevealsToDualMasks(
  titleMask: string,
  artistMask: string,
  reveals: readonly CharRevealDto[],
): { titleMask: string; artistMask: string } {
  if (reveals.length === 0) {
    return { titleMask, artistMask };
  }

  const titleReveals: CharRevealDto[] = [];
  const artistReveals: CharRevealDto[] = [];
  for (const reveal of reveals) {
    if (
      reveal.target === RevealTarget.Artist ||
      reveal.target === 'Artist' ||
      reveal.target === 'artist'
    ) {
      artistReveals.push(reveal);
    } else {
      titleReveals.push(reveal);
    }
  }

  return {
    titleMask: titleReveals.length > 0 ? applyRevealsToMask(titleMask, titleReveals) : titleMask,
    artistMask: artistReveals.length > 0 ? applyRevealsToMask(artistMask, artistReveals) : artistMask,
  };
}

/**
 * Splits a masked title into space-delimited word tokens so mobile boards can wrap at word boundaries
 * without breaking individual words across lines.
 */
export function splitMaskWords(mask: string): string[] {
  const trimmed = mask.trim();
  if (!trimmed) {
    return [];
  }

  return trimmed.split(/\s+/).filter((word) => word.length > 0);
}

/**
 * Clamps requested round count to the valid `[5, 20]` range.
 */
export function clampTotalRounds(totalRounds: number): number {
  if (!Number.isFinite(totalRounds)) {
    return DEFAULT_TOTAL_ROUNDS;
  }

  return Math.min(MAX_TOTAL_ROUNDS, Math.max(MIN_TOTAL_ROUNDS, Math.round(totalRounds)));
}

/**
 * Clamps between-round summary auto-advance delay to `[3000, 30000]` milliseconds.
 */
export function clampSummaryDurationMs(durationMs: number): number {
  if (!Number.isFinite(durationMs)) {
    return DEFAULT_SUMMARY_DURATION_MS;
  }

  return Math.min(
    MAX_SUMMARY_DURATION_MS,
    Math.max(MIN_SUMMARY_DURATION_MS, Math.round(durationMs)),
  );
}

/**
 * Formats a millisecond duration as `m:ss` (e.g. `0:05`, `0:30`, `1:05`).
 */
export function formatDurationMs(durationMs: number): string {
  if (!Number.isFinite(durationMs) || durationMs <= 0) {
    return '0:00';
  }

  const totalSeconds = Math.floor(durationMs / 1000);
  const minutes = Math.floor(totalSeconds / 60);
  const seconds = totalSeconds % 60;
  return `${minutes}:${seconds.toString().padStart(2, '0')}`;
}
