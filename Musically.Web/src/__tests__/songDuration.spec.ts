import { describe, expect, it } from 'vitest';
import { createSSRApp, h } from 'vue';
import { renderToString } from 'vue/server-renderer';
import HostGameRulesPanel from '@/components/host/rules/HostGameRulesPanel.vue';
import { GameRulesPreset } from '@/types/game';
import {
  clampSongDurationSeconds,
  CLASSIC_ROOM_OPTIONS,
  detectGameRulesPreset,
  GAME_RULES_PRESETS,
} from '@/utils/gameRulePresets';

describe('Configurable song duration rules (#171)', () => {
  it('clamps song duration to 15-90 seconds', () => {
    expect(clampSongDurationSeconds(5)).toBe(15);
    expect(clampSongDurationSeconds(15)).toBe(15);
    expect(clampSongDurationSeconds(45)).toBe(45);
    expect(clampSongDurationSeconds(90)).toBe(90);
    expect(clampSongDurationSeconds(180)).toBe(90);
    expect(clampSongDurationSeconds(Number.NaN)).toBe(60);
  });

  it('defaults Classic to 60s, SpeedBlitz to 30s, and detects Custom when duration diverges', () => {
    expect(CLASSIC_ROOM_OPTIONS.pacing.songDurationSeconds).toBe(60);
    const speedBlitz = GAME_RULES_PRESETS.find((p) => p.preset === GameRulesPreset.SpeedBlitz);
    expect(speedBlitz?.options.pacing.songDurationSeconds).toBe(30);
    expect(
      detectGameRulesPreset({
        ...CLASSIC_ROOM_OPTIONS,
        pacing: { ...CLASSIC_ROOM_OPTIONS.pacing, songDurationSeconds: 45 },
      }),
    ).toBe(GameRulesPreset.Custom);
  });

  it('renders song duration preset pills and number input in HostGameRulesPanel', async () => {
    const app = createSSRApp({
      render: () =>
        h(HostGameRulesPanel, {
          modelValue: CLASSIC_ROOM_OPTIONS,
        }),
    });
    const html = await renderToString(app);
    expect(html).toContain('data-testid="song-duration-pill-20"');
    expect(html).toContain('data-testid="song-duration-pill-30"');
    expect(html).toContain('data-testid="song-duration-pill-45"');
    expect(html).toContain('data-testid="song-duration-pill-60"');
    expect(html).toContain('data-testid="song-duration-input"');
  });
});
