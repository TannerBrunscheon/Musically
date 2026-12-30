<script setup lang="ts">
import { Disc3 } from '@lucide/vue';
import { computed, onScopeDispose, ref, watch } from 'vue';
import { splitMaskWords } from '@/utils/maskUtils';
import { splitBalancedStageLines } from '@/utils/stageBoardLayout';

const props = withDefaults(
  defineProps<{
    mask: string;
    label?: string;
    variant?: 'title' | 'artist';
    isPaused?: boolean;
    solved?: boolean;
    compact?: boolean;
    stageMode?: boolean;
    stageLines?: string[];
    stageCols?: number;
    stageTotalRows?: number;
  }>(),
  {
    label: 'Song title reveal board',
    variant: 'title',
    isPaused: false,
    solved: false,
    compact: false,
    stageMode: false,
    stageLines: undefined,
    stageCols: 14,
    stageTotalRows: 2,
  },
);

const words = computed(() => splitMaskWords(props.mask));
const effectiveStageLines = computed(() => {
  const lines = props.stageLines ?? splitBalancedStageLines(props.mask);
  return lines.map((line) => splitMaskWords(line));
});

const poppingIndices = ref<Set<number>>(new Set());
const solveWaveActive = ref(false);
let popTimerId: ReturnType<typeof setTimeout> | null = null;
let waveTimerId: ReturnType<typeof setTimeout> | null = null;

function isLetterOrDigit(char: string): boolean {
  return /^[\p{L}\p{N}]$/u.test(char);
}

watch(
  () => props.mask,
  (next, prev) => {
    if (!prev || next.length !== prev.length) {
      poppingIndices.value = new Set();
      return;
    }

    const added = new Set<number>();
    let letterIdx = 0;
    for (let i = 0; i < next.length; i += 1) {
      const nextChar = next.charAt(i);
      const prevChar = prev.charAt(i);
      if (/\s/.test(nextChar)) {
        continue;
      }
      if (prevChar === '_' && isLetterOrDigit(nextChar)) {
        added.add(letterIdx);
      }
      letterIdx += 1;
    }

    if (added.size > 0) {
      const merged = new Set(poppingIndices.value);
      for (const idx of added) {
        merged.add(idx);
      }
      poppingIndices.value = merged;
      if (popTimerId !== null) {
        clearTimeout(popTimerId);
      }
      popTimerId = setTimeout(() => {
        poppingIndices.value = new Set();
        popTimerId = null;
      }, 400);
    }
  },
);

watch(
  () => props.solved,
  (nowSolved, wasSolved) => {
    if (nowSolved && !wasSolved) {
      solveWaveActive.value = true;
      if (waveTimerId !== null) {
        clearTimeout(waveTimerId);
      }
      waveTimerId = setTimeout(() => {
        solveWaveActive.value = false;
        waveTimerId = null;
      }, 1200);
    } else if (!nowSolved) {
      solveWaveActive.value = false;
    }
  },
);

onScopeDispose(() => {
  if (popTimerId !== null) {
    clearTimeout(popTimerId);
  }
  if (waveTimerId !== null) {
    clearTimeout(waveTimerId);
  }
});

function tileClasses(char: string, flatIdx: number, isStage: boolean): string[] {
  const classes: string[] = [isStage ? 'stage-tile' : 'reveal-tile'];

  if (char === '_') {
    classes.push('reveal-tile--hidden');
  } else if (isLetterOrDigit(char)) {
    if (props.solved) {
      classes.push('reveal-tile--revealed', 'reveal-tile--solved');
    } else {
      classes.push(
        'reveal-tile--revealed',
        props.variant === 'artist' ? 'reveal-tile--artist' : 'reveal-tile--title',
      );
    }

    if (solveWaveActive.value) {
      classes.push('cp-tile-pop-wave');
    } else if (poppingIndices.value.has(flatIdx)) {
      classes.push('cp-tile-pop');
    }
  } else {
    classes.push(isStage ? 'stage-tile--punct' : 'reveal-tile--punct');
  }

  return classes;
}

function flatIndexForWords(wordList: readonly string[], wordIdx: number, charIdx: number): number {
  let offset = 0;
  for (let i = 0; i < wordIdx; i += 1) {
    offset += wordList[i]?.length ?? 0;
  }
  return offset + charIdx;
}

function flatIndexForStageLine(lineIdx: number, wordIdx: number, charIdx: number): number {
  let offset = 0;
  for (let l = 0; l < lineIdx; l += 1) {
    for (const w of effectiveStageLines.value[l] ?? []) {
      offset += w.length;
    }
  }
  const lineWords = effectiveStageLines.value[lineIdx] ?? [];
  return offset + flatIndexForWords(lineWords, wordIdx, charIdx);
}
</script>

<template>
  <div
    v-if="stageMode"
    class="stage-board"
    :class="{ 'stage-board--paused': isPaused }"
    :style="{ '--cols': String(stageCols), '--rows': String(stageTotalRows) }"
    role="region"
    :aria-label="label"
  >
    <template v-if="effectiveStageLines.length > 0">
      <div
        v-for="(lineWords, lineIdx) in effectiveStageLines"
        :key="`line-${lineIdx}`"
        class="stage-row"
      >
        <div
          v-for="(word, wordIdx) in lineWords"
          :key="`l${lineIdx}-w${wordIdx}-${word.length}`"
          class="stage-word"
        >
          <span
            v-for="(char, charIdx) in word.split('')"
            :key="`l${lineIdx}-w${wordIdx}-c${charIdx}`"
            :class="tileClasses(char, flatIndexForStageLine(lineIdx, wordIdx, charIdx), true)"
            :style="{ '--tile-idx': String(flatIndexForStageLine(lineIdx, wordIdx, charIdx)) }"
            :aria-hidden="char === '_'"
          >
            {{ char === '_' ? '' : char }}
          </span>
        </div>
      </div>
    </template>
    <div v-else class="text-ink-muted text-sm py-2 inline-flex items-center gap-2">
      <Disc3 :size="16" aria-hidden="true" />
      <span>Preparing song board...</span>
    </div>
  </div>

  <div
    v-else
    class="reveal-board"
    :class="{
      'reveal-board--compact': compact,
      'reveal-board--paused': isPaused,
      'reveal-board--solved': solved,
    }"
    role="region"
    :aria-label="label"
  >
    <template v-if="words.length > 0">
      <div v-for="(word, wordIdx) in words" :key="`${wordIdx}-${word.length}`" class="reveal-word">
        <span
          v-for="(char, charIdx) in word.split('')"
          :key="`${wordIdx}-${charIdx}`"
          :class="tileClasses(char, flatIndexForWords(words, wordIdx, charIdx), false)"
          :style="{ '--tile-idx': String(flatIndexForWords(words, wordIdx, charIdx)) }"
          :aria-hidden="char === '_'"
        >
          {{ char === '_' ? '' : char }}
        </span>
      </div>
    </template>
    <div v-else class="text-ink-muted text-sm py-2 inline-flex items-center gap-2">
      <Disc3 :size="16" aria-hidden="true" />
      <span>Preparing song board...</span>
    </div>
  </div>
</template>
