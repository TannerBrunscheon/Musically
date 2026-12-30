import { describe, expect, it } from 'vitest';
import {
  DecayCurve,
  GameRulesPreset,
  RevealOrder,
  RevealTargetMode,
  ShowWordStructure,
} from '@/types/game';
import { CLASSIC_ROOM_OPTIONS, cloneRoomOptions } from '@/utils/gameRulePresets';
import {
  buildDecaySparkline,
  calculateDecayPoints,
  countAdvancedTweaksFromPreset,
  simulateSampleReveal,
} from '@/utils/ruleVisualizers';

describe('ruleVisualizers pure helpers (#191-s2)', () => {
  it('computes decay points matching ScoreCalculator.cs across all 4 curves', () => {
    const base = { maxSongPoints: 1000, minFloorPoints: 150 };

    // Linear
    expect(calculateDecayPoints(0, 60, { ...base, decayCurve: DecayCurve.Linear })).toBe(1000);
    expect(calculateDecayPoints(30, 60, { ...base, decayCurve: DecayCurve.Linear })).toBe(575);
    expect(calculateDecayPoints(60, 60, { ...base, decayCurve: DecayCurve.Linear })).toBe(150);

    // Flat
    expect(calculateDecayPoints(0, 60, { ...base, decayCurve: DecayCurve.Flat })).toBe(1000);
    expect(calculateDecayPoints(45, 60, { ...base, decayCurve: DecayCurve.Flat })).toBe(1000);
    expect(calculateDecayPoints(60, 60, { ...base, decayCurve: DecayCurve.Flat })).toBe(1000);

    // Stepped (1.0 / 0.67 / 0.33 / 0.0)
    expect(calculateDecayPoints(5, 60, { ...base, decayCurve: DecayCurve.Stepped })).toBe(1000);
    expect(calculateDecayPoints(20, 60, { ...base, decayCurve: DecayCurve.Stepped })).toBe(720);
    expect(calculateDecayPoints(40, 60, { ...base, decayCurve: DecayCurve.Stepped })).toBe(431);
    expect(calculateDecayPoints(55, 60, { ...base, decayCurve: DecayCurve.Stepped })).toBe(150);

    // Exponential ((1 - t)^2)
    expect(calculateDecayPoints(0, 60, { ...base, decayCurve: DecayCurve.Exponential })).toBe(1000);
    expect(calculateDecayPoints(30, 60, { ...base, decayCurve: DecayCurve.Exponential })).toBe(363);
    expect(calculateDecayPoints(60, 60, { ...base, decayCurve: DecayCurve.Exponential })).toBe(150);

    // Clamps minFloorPoints <= maxSongPoints
    expect(
      calculateDecayPoints(30, 60, { decayCurve: DecayCurve.Linear, maxSongPoints: 500, minFloorPoints: 900 }),
    ).toBe(500);
  });

  it('builds SVG sparkline polyline and areaPath for smooth and stepped curves', () => {
    const linear = buildDecaySparkline(
      { decayCurve: DecayCurve.Linear, maxSongPoints: 1000, minFloorPoints: 200 },
      60,
    );
    expect(linear.polyline.split(' ').length).toBeGreaterThan(10);
    expect(linear.areaPath.startsWith('M ')).toBe(true);
    expect(linear.areaPath.endsWith(' Z')).toBe(true);
    expect(linear.startPoints).toBe(1000);
    expect(linear.midPoints).toBe(600);
    expect(linear.endPoints).toBe(200);

    const stepped = buildDecaySparkline(
      { decayCurve: DecayCurve.Stepped, maxSongPoints: 1000, minFloorPoints: 150 },
      60,
    );
    expect(stepped.polyline.split(' ').length).toBe(8);
  });

  it('simulates sample reveal across silence, maxRevealPercent=0, target modes, orders, and word structures', () => {
    const base = { ...CLASSIC_ROOM_OPTIONS.reveals };

    // During initial silence: 0 revealed
    const silent = simulateSampleReveal({ ...base, initialSilenceSeconds: 10 }, 60, 5);
    expect(silent.revealedCount).toBe(0);
    expect(silent.titleMask).toBe("___'_ ____ __ ___");
    expect(silent.artistMask).toBe('_____');

    // Audio-only (maxRevealPercent = 0)
    const audioOnly = simulateSampleReveal({ ...base, maxRevealPercent: 0 }, 60, 60);
    expect(audioOnly.revealedCount).toBe(0);

    // TitleOnly leaves Artist completely masked
    const titleOnly = simulateSampleReveal(
      { ...base, revealTargetMode: RevealTargetMode.TitleOnly, revealOrder: RevealOrder.LeftToRight },
      60,
      60,
    );
    expect(titleOnly.titleMask).toBe("Don't Stop Me Now");
    expect(titleOnly.artistMask).toBe('_____');

    // ArtistOnly leaves Title completely masked
    const artistOnly = simulateSampleReveal(
      { ...base, revealTargetMode: RevealTargetMode.ArtistOnly, revealOrder: RevealOrder.LeftToRight },
      60,
      60,
    );
    expect(artistOnly.titleMask).toBe("___'_ ____ __ ___");
    expect(artistOnly.artistMask).toBe('Queen');

    // WordStartsFirst reveals D, Q early (and does not treat 't' in Don't as a word start)
    const wordStarts = simulateSampleReveal(
      { ...base, initialSilenceSeconds: 0, finalRevealBufferSeconds: 0, revealOrder: RevealOrder.WordStartsFirst, revealTargetMode: RevealTargetMode.SeparateBalancedPools },
      60,
      15,
    );
    expect(wordStarts.titleMask.startsWith('D')).toBe(true);
    expect(wordStarts.titleMask[4]).toBe('_');
    expect(wordStarts.artistMask.startsWith('Q')).toBe(true);

    // HiddenBoundaries strips spaces and punctuation
    const hidden = simulateSampleReveal(
      { ...base, maxRevealPercent: 0, showWordStructure: ShowWordStructure.HiddenBoundaries },
      60,
      30,
    );
    expect(hidden.titleMask).not.toContain(' ');
    expect(hidden.titleMask).not.toContain("'");
    expect(hidden.titleMask.length).toBe(13); // "DontStopMeNow"

    // WordLengthsOnly (Spaces Only) preserves spaces while stripping punctuation
    const lengths = simulateSampleReveal(
      { ...base, maxRevealPercent: 0, showWordStructure: ShowWordStructure.WordLengthsOnly },
      60,
      30,
    );
    expect(lengths.titleMask).toBe('____ ____ __ ___');
  });

  it('counts only Advanced tweaks relative to the baseline preset', () => {
    const clean = cloneRoomOptions(CLASSIC_ROOM_OPTIONS);
    expect(countAdvancedTweaksFromPreset(clean, GameRulesPreset.Classic)).toEqual({
      preset: GameRulesPreset.Classic,
      label: 'Classic',
      count: 0,
    });

    // Changing a Core field (songDurationSeconds) does not count as an Advanced tweak
    clean.pacing.songDurationSeconds = 45;
    expect(countAdvancedTweaksFromPreset(clean, GameRulesPreset.Classic).count).toBe(0);

    // Changing 2 Advanced fields increments count to 2
    clean.matching.wrongGuessCooldownMs = 2000;
    clean.scoring.decayCurve = DecayCurve.Exponential;
    expect(countAdvancedTweaksFromPreset(clean, GameRulesPreset.Classic)).toEqual({
      preset: GameRulesPreset.Classic,
      label: 'Classic',
      count: 2,
    });
  });
});
