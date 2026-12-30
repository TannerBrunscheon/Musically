import { describe, expect, it } from 'vitest';
import { type ComponentInternalInstance, createSSRApp, h } from 'vue';
import { renderToString } from 'vue/server-renderer';
import HostGameRulesPanel from '@/components/host/rules/HostGameRulesPanel.vue';
import { EndSongEarlyMode, GameRulesPreset } from '@/types/game';
import {
  clampSongDurationSeconds,
  CLASSIC_ROOM_OPTIONS,
  cloneRoomOptions,
  detectGameRulesPreset,
  GAME_RULES_PRESETS,
} from '@/utils/gameRulePresets';

describe('Configurable song duration & Game Rules progressive disclosure (#171, #191-s2)', () => {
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

  it('renders Core Rules up front and collapses Advanced Rules by default with tweak badge & reset', async () => {
    const app = createSSRApp({
      render: () =>
        h(HostGameRulesPanel, {
          modelValue: CLASSIC_ROOM_OPTIONS,
        }),
    });
    const html = await renderToString(app);
    expect(html).toContain('data-testid="core-rules-section"');
    expect(html).toContain('data-testid="song-duration-pill-20"');
    expect(html).toContain('data-testid="song-duration-pill-30"');
    expect(html).toContain('data-testid="song-duration-pill-45"');
    expect(html).toContain('data-testid="song-duration-pill-60"');
    expect(html).toContain('data-testid="song-duration-input"');
    expect(html).toContain('aria-label="Required Targets"');
    expect(html).toContain('aria-label="Scoring Style"');
    expect(html).toContain('data-testid="advanced-rules-toggle"');
    expect(html).toContain('aria-expanded="false"');
    expect(html).not.toContain('data-testid="scoring-decay-sparkline"');
    expect(html).not.toContain('data-testid="advanced-tweaked-badge"');
    expect(html).not.toContain('data-testid="reset-to-preset-btn"');

    // Tweaked advanced rule shows badge & reset button even while collapsed
    const tweaked = cloneRoomOptions(CLASSIC_ROOM_OPTIONS);
    tweaked.matching.wrongGuessCooldownMs = 2500;
    const tweakedHtml = await renderToString(
      createSSRApp({
        render: () => h(HostGameRulesPanel, { modelValue: tweaked }),
      }),
    );
    expect(tweakedHtml).toContain('data-testid="advanced-tweaked-badge"');
    expect(tweakedHtml).toContain('1 tweaked from Classic');
    expect(tweakedHtml).toContain('data-testid="reset-to-preset-btn"');
  });

  it('renders visualizers, seconds cooldown, segmented controls, and hidden threshold when Advanced is expanded', async () => {
    const expandedApp = createSSRApp({
      render: () =>
        h(HostGameRulesPanel, {
          modelValue: CLASSIC_ROOM_OPTIONS,
        }),
    });
    expandedApp.mixin({
      created(this: { $: ComponentInternalInstance }) {
        const exposed = this.$.exposed as unknown as { advancedOpen?: { value: boolean } };
        if (exposed?.advancedOpen) {
          exposed.advancedOpen.value = true;
        }
      },
    });
    const html = await renderToString(expandedApp);
    expect(html).toContain('data-testid="scoring-decay-sparkline"');
    expect(html).toContain('data-testid="reveal-rules-preview"');
    expect(html).toContain('data-testid="reveal-preview-scrubber"');
    expect(html).toContain('aria-label="Word Structure"');
    expect(html).toContain('aria-label="Typo Tolerance"');
    expect(html).toContain('Wrong Cooldown (sec)');
    expect(html).toContain('data-testid="wrong-cooldown-seconds-input"');
    expect(html).not.toContain('id="ruleEndSongEarlyThreshold"');

    // PercentSolved reveals End Song Early Threshold
    const pctOpts = cloneRoomOptions(CLASSIC_ROOM_OPTIONS);
    pctOpts.pacing.endSongEarlyMode = EndSongEarlyMode.PercentSolved;
    const pctApp = createSSRApp({
      render: () => h(HostGameRulesPanel, { modelValue: pctOpts }),
    });
    pctApp.mixin({
      created(this: { $: ComponentInternalInstance }) {
        const exposed = this.$.exposed as unknown as { advancedOpen?: { value: boolean } };
        if (exposed?.advancedOpen) {
          exposed.advancedOpen.value = true;
        }
      },
    });
    const pctHtml = await renderToString(pctApp);
    expect(pctHtml).toContain('id="ruleEndSongEarlyThreshold"');
  });
});
