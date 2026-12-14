import { RevealTarget, type CharRevealDto } from '@/types/game';

export const MIN_TOTAL_ROUNDS = 5;
export const MAX_TOTAL_ROUNDS = 20;
export const DEFAULT_TOTAL_ROUNDS = 10;

export const MIN_GAME_ROUNDS = 1;
export const DEFAULT_GAME_ROUNDS = 3;
export const MIN_SONGS_PER_ROUND = 1;
export const MAX_SONGS_PER_ROUND = 50;
export const DEFAULT_SONGS_PER_ROUND = 5;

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

export type HostRevealSlotState = 'revealed' | 'hidden' | 'punct';

export interface HostRevealSlot {
  char: string;
  state: HostRevealSlotState;
}

export interface HostRevealRow {
  words: HostRevealSlot[][];
  revealedLetters: number;
  totalLetters: number;
}

const LETTER_OR_DIGIT_RE = /^[\p{L}\p{N}]$/u;

/**
 * Aligns a live player/stage mask with the host's known full answer so the Host Console can render
 * word-wrapped tiles distinguishing revealed letters (visible to players) from dimmed ghosted letters
 * (still hidden to players).
 */
export function buildHostRevealRow(mask: string, answer?: string | null): HostRevealRow {
  if (!mask || !mask.trim()) {
    return { words: [], revealedLetters: 0, totalLetters: 0 };
  }

  let effectiveMask = mask;
  let alignedAnswer: string | null = null;
  if (answer) {
    if (answer.length === mask.length) {
      alignedAnswer = answer;
    } else if (answer.trim().length === mask.trim().length) {
      effectiveMask = mask.trim();
      alignedAnswer = answer.trim();
    }
  }

  const words: HostRevealSlot[][] = [];
  let currentWord: HostRevealSlot[] = [];
  let revealedLetters = 0;
  let totalLetters = 0;

  for (let i = 0; i < effectiveMask.length; i += 1) {
    const maskChar = effectiveMask.charAt(i);
    if (/\s/.test(maskChar)) {
      if (currentWord.length > 0) {
        words.push(currentWord);
        currentWord = [];
      }
      continue;
    }

    if (maskChar === '_') {
      totalLetters += 1;
      currentWord.push({
        char: alignedAnswer ? alignedAnswer.charAt(i) : '',
        state: 'hidden',
      });
    } else if (LETTER_OR_DIGIT_RE.test(maskChar)) {
      totalLetters += 1;
      revealedLetters += 1;
      currentWord.push({
        char: maskChar,
        state: 'revealed',
      });
    } else {
      currentWord.push({
        char: maskChar,
        state: 'punct',
      });
    }
  }

  if (currentWord.length > 0) {
    words.push(currentWord);
  }

  return { words, revealedLetters, totalLetters };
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
 * Clamps configurable Game rounds to `[1, 20]`.
 */
export function clampGameRounds(totalRounds: number): number {
  if (!Number.isFinite(totalRounds)) {
    return DEFAULT_GAME_ROUNDS;
  }

  return Math.min(MAX_TOTAL_ROUNDS, Math.max(MIN_GAME_ROUNDS, Math.round(totalRounds)));
}

/**
 * Clamps configurable songs per round to `[1, 50]`.
 */
export function clampSongsPerRound(songsPerRound: number): number {
  if (!Number.isFinite(songsPerRound)) {
    return DEFAULT_SONGS_PER_ROUND;
  }

  return Math.min(MAX_SONGS_PER_ROUND, Math.max(MIN_SONGS_PER_ROUND, Math.round(songsPerRound)));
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
