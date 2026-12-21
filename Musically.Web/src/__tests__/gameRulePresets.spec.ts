import { describe, expect, it } from 'vitest';
import {
  DecayCurve,
  EndSongEarlyMode,
  GameRulesPreset,
  RevealOrder,
  TypoTolerance,
} from '@/types/game';
import {
  CLASSIC_ROOM_OPTIONS,
  cloneRoomOptions,
  DECAY_CURVE_OPTIONS,
  detectGameRulesPreset,
  GAME_RULES_PRESETS,
  getDecayCurveDescription,
  getGameRulesPresetLabel,
} from '@/utils/gameRulePresets';

describe('gameRulePresets', () => {
  it('exposes all 4 built-in presets with plain-English descriptions', () => {
    expect(GAME_RULES_PRESETS).toHaveLength(4);
    for (const def of GAME_RULES_PRESETS) {
      expect(def.label.trim().length).toBeGreaterThan(0);
      expect(def.description.trim().length).toBeGreaterThan(0);
      expect(detectGameRulesPreset(def.options)).toBe(def.preset);
      expect(getGameRulesPresetLabel(def.preset)).toBe(def.label);
    }
  });

  it('exposes plain-English descriptions for every DecayCurve', () => {
    expect(DECAY_CURVE_OPTIONS).toHaveLength(4);
    for (const curve of [
      DecayCurve.Linear,
      DecayCurve.Flat,
      DecayCurve.Stepped,
      DecayCurve.Exponential,
    ]) {
      expect(getDecayCurveDescription(curve).trim().length).toBeGreaterThan(0);
    }
  });

  it('switches to Custom when any Lobby-locked rule diverges from a preset', () => {
    const edited = cloneRoomOptions(CLASSIC_ROOM_OPTIONS);
    edited.scoring.wrongGuessPenalty = 25;
    expect(detectGameRulesPreset(edited)).toBe(GameRulesPreset.Custom);
    expect(getGameRulesPresetLabel(GameRulesPreset.Custom)).toBe('Custom');
  });

  it('keeps preset identity when only live Settings fields change', () => {
    const edited = cloneRoomOptions(CLASSIC_ROOM_OPTIONS);
    edited.autoAdvanceEnabled = true;
    edited.summaryDurationMs = 7000;
    edited.scoreboardRevealIntervalMs = 2000;
    expect(detectGameRulesPreset(edited)).toBe(GameRulesPreset.Classic);
  });

  it('matches approved preset values', () => {
    const party = GAME_RULES_PRESETS.find((p) => p.preset === GameRulesPreset.PartyCasual)!;
    expect(party.options.matching.typoTolerance).toBe(TypoTolerance.Forgiving);
    expect(party.options.reveals.revealOrder).toBe(RevealOrder.CommonFirst);
    expect(party.options.matching.wrongGuessCooldownMs).toBe(0);
    expect(party.options.pacing.allowPlayerPass).toBe(true);

    const hardcore = GAME_RULES_PRESETS.find((p) => p.preset === GameRulesPreset.HardcorePurist)!;
    expect(hardcore.options.reveals.maxRevealPercent).toBe(0);
    expect(hardcore.options.scoring.wrongGuessPenalty).toBe(50);

    const speed = GAME_RULES_PRESETS.find((p) => p.preset === GameRulesPreset.SpeedBlitz)!;
    expect(speed.options.pacing.endSongEarlyMode).toBe(EndSongEarlyMode.FirstNSolvers);
    expect(speed.options.pacing.endSongEarlyThreshold).toBe(3);
    expect(speed.options.autoAdvanceEnabled).toBe(true);
    expect(speed.options.summaryDurationMs).toBe(5000);
  });
});
