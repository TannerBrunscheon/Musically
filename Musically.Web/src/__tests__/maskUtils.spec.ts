import { describe, expect, it } from 'vitest';
import {
  applyRevealsToDualMasks,
  applyRevealsToMask,
  buildHostRevealRow,
  clampGameRounds,
  clampSongsPerRound,
  clampSummaryDurationMs,
  clampTotalRounds,
  DEFAULT_ROUND_DURATION_MS,
  formatDurationMs,
  splitMaskWords,
} from '@/utils/maskUtils';
import { RevealTarget } from '@/types/game';

describe('maskUtils', () => {
  it('applies character reveals cleanly and ignores out-of-bounds indices', () => {
    const initial = '____ __ _____';
    const updated = applyRevealsToMask(initial, [
      { index: 0, char: 'B' },
      { index: 5, char: 'i' },
      { index: -1, char: 'X' },
      { index: 99, char: 'Z' },
    ]);

    expect(updated).toBe('B___ i_ _____');

    const dual = applyRevealsToDualMasks('____', '___', [
      { index: 0, char: 'S', target: RevealTarget.Title },
      { index: 1, char: 'o', target: RevealTarget.Artist },
      { index: 2, char: 'T', target: 'Artist' },
    ]);
    expect(dual).toEqual({ titleMask: 'S___', artistMask: '_oT' });
    expect(DEFAULT_ROUND_DURATION_MS).toBe(60000);
  });

  it('splits masked titles into mobile-friendly word tokens', () => {
    expect(splitMaskWords('')).toEqual([]);
    expect(splitMaskWords('   ')).toEqual([]);
    expect(splitMaskWords('____ & __.')).toEqual(['____', '&', '__.']);
    expect(splitMaskWords('  ____   ____  ')).toEqual(['____', '____']);
  });

  it('clamps totalRounds and summaryDurationMs to contract bounds', () => {
    expect(clampTotalRounds(1)).toBe(5);
    expect(clampTotalRounds(5)).toBe(5);
    expect(clampTotalRounds(12.4)).toBe(12);
    expect(clampTotalRounds(50)).toBe(20);
    expect(clampTotalRounds(Number.NaN)).toBe(10);

    expect(clampSummaryDurationMs(500)).toBe(3000);
    expect(clampSummaryDurationMs(3000)).toBe(3000);
    expect(clampSummaryDurationMs(15000)).toBe(15000);
    expect(clampSummaryDurationMs(90000)).toBe(30000);
    expect(clampSummaryDurationMs(Number.POSITIVE_INFINITY)).toBe(10000);
  });

  it('clamps configurable game rounds and songs per round to contract bounds', () => {
    expect(clampGameRounds(0)).toBe(1);
    expect(clampGameRounds(3)).toBe(3);
    expect(clampGameRounds(99)).toBe(20);
    expect(clampSongsPerRound(0)).toBe(1);
    expect(clampSongsPerRound(5)).toBe(5);
    expect(clampSongsPerRound(200)).toBe(50);
  });

  it('formats durations in m:ss format', () => {
    expect(formatDurationMs(-500)).toBe('0:00');
    expect(formatDurationMs(0)).toBe('0:00');
    expect(formatDurationMs(5000)).toBe('0:05');
    expect(formatDurationMs(30000)).toBe('0:30');
    expect(formatDurationMs(65400)).toBe('1:05');
    expect(formatDurationMs(Number.NaN)).toBe('0:00');
  });

  it('builds aligned host reveal words with revealed letters, ghosted hidden letters, and punctuation', () => {
    const row = buildHostRevealRow('___rl_g__ B_ul_v__d', 'Starlight Boulevard');
    expect(row.words).toHaveLength(2);
    expect(row.totalLetters).toBe(18);
    expect(row.revealedLetters).toBe(8);
    expect(row.words[0]?.[0]).toEqual({ char: 'S', state: 'hidden' });
    expect(row.words[0]?.[3]).toEqual({ char: 'r', state: 'revealed' });
    expect(row.words[1]?.[0]).toEqual({ char: 'B', state: 'revealed' });
    expect(row.words[1]?.[1]).toEqual({ char: 'o', state: 'hidden' });

    const punctRow = buildHostRevealRow("_'m _k!", "I'm Ok!");
    expect(punctRow.totalLetters).toBe(4);
    expect(punctRow.revealedLetters).toBe(2);
    expect(punctRow.words[0]?.[1]).toEqual({ char: "'", state: 'punct' });
    expect(punctRow.words[1]?.[2]).toEqual({ char: '!', state: 'punct' });

    // Falls back gracefully when answer is absent or mismatched length
    const fallbackRow = buildHostRevealRow('_ch_ V_l__y', null);
    expect(fallbackRow.words).toHaveLength(2);
    expect(fallbackRow.words[0]?.[0]).toEqual({ char: '', state: 'hidden' });
    expect(fallbackRow.words[0]?.[1]).toEqual({ char: 'c', state: 'revealed' });
  });
});
