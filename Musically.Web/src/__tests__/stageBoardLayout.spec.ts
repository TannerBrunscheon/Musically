import { createSSRApp, h } from 'vue';
import { renderToString } from 'vue/server-renderer';
import { describe, expect, it } from 'vitest';
import RevealBoard from '@/components/RevealBoard.vue';
import {
  computeBeatMeterState,
  computeEffectiveCols,
  computeSharedStageCols,
  splitBalancedStageLines,
  STAGE_BEAT_METER_BLOCKS,
  STAGE_MIN_COLS,
} from '@/utils/stageBoardLayout';

describe('stageBoardLayout (#169 Slice 2)', () => {
  it('splitBalancedStageLines returns empty, single line, single long word, and balanced 2-row splits', () => {
    expect(splitBalancedStageLines('   ')).toEqual([]);
    expect(splitBalancedStageLines('_____ ___')).toEqual(['_____ ___']);
    expect(splitBalancedStageLines('____________________')).toEqual(['____________________']);

    const longTitle = '_________ ________ _______ ____';
    const lines = splitBalancedStageLines(longTitle, 18);
    expect(lines).toHaveLength(2);
    expect(lines[0]).toBe('_________ ________');
    expect(lines[1]).toBe('_______ ____');
  });

  it('computeEffectiveCols enforces minimum 8 and includes word/letter gap weighting', () => {
    expect(computeEffectiveCols('____')).toBe(STAGE_MIN_COLS);
    const cols = computeEffectiveCols('________ ____');
    // 12 letters + 1 word gap (0.65) + 10 intra-word gaps (1.40) = 14.05
    expect(cols).toBeCloseTo(14.05, 2);
  });

  it('computeSharedStageCols computes one shared cols value across both Title and Artist', () => {
    const result = computeSharedStageCols('_________ ________ _______ ____', '_____');
    expect(result.titleLines).toHaveLength(2);
    expect(result.artistLines).toEqual(['_____']);
    expect(result.cols).toBeCloseTo(
      Math.max(
        computeEffectiveCols(result.titleLines[0]!),
        computeEffectiveCols(result.titleLines[1]!),
      ),
      2,
    );
  });

  it('computeBeatMeterState scales cleanly across 30s/45s/60s and triggers urgency at <= 10s', () => {
    expect(computeBeatMeterState(60_000, 60_000)).toEqual({
      litBlocks: STAGE_BEAT_METER_BLOCKS,
      isUrgent: false,
    });
    expect(computeBeatMeterState(15_000, 30_000)).toEqual({
      litBlocks: 15,
      isUrgent: false,
    });
    expect(computeBeatMeterState(10_000, 45_000)).toEqual({
      litBlocks: Math.ceil((10_000 / 45_000) * 30),
      isUrgent: true,
    });
    expect(computeBeatMeterState(0, 60_000)).toEqual({
      litBlocks: 0,
      isUrgent: true,
    });
    expect(computeBeatMeterState(-5_000, 60_000)).toEqual({
      litBlocks: 0,
      isUrgent: true,
    });
  });

  it('RevealBoard renders title, artist, solved, and locked-geometry stageMode classes', async () => {
    const titleHtml = await renderToString(
      createSSRApp({
        render: () => h(RevealBoard, { mask: 'B__H_M__N', variant: 'title' }),
      }),
    );
    expect(titleHtml).toContain('reveal-tile--title');
    expect(titleHtml).not.toContain('reveal-tile--artist');

    const artistHtml = await renderToString(
      createSSRApp({
        render: () => h(RevealBoard, { mask: 'Q___N', variant: 'artist' }),
      }),
    );
    expect(artistHtml).toContain('reveal-tile--artist');
    expect(artistHtml).not.toContain('reveal-tile--title');

    const solvedHtml = await renderToString(
      createSSRApp({
        render: () => h(RevealBoard, { mask: 'QUEEN', variant: 'artist', solved: true }),
      }),
    );
    expect(solvedHtml).toContain('reveal-tile--solved');
    expect(solvedHtml).toContain('reveal-board--solved');

    const stageHtml = await renderToString(
      createSSRApp({
        render: () =>
          h(RevealBoard, {
            mask: 'B__H_M__N R__PS__Y',
            variant: 'title',
            stageMode: true,
            stageLines: ['B__H_M__N', 'R__PS__Y'],
            stageCols: 12.5,
          }),
      }),
    );
    expect(stageHtml).toContain('stage-board');
    expect(stageHtml).toContain('--cols:12.5');
    expect(stageHtml).toContain('stage-row');
    expect(stageHtml).toContain('stage-tile');
    expect(stageHtml).toContain('reveal-tile--title');
  });
});
