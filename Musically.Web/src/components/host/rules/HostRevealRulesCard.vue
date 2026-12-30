<script setup lang="ts">
import { Type } from '@lucide/vue';
import { computed, ref, watch } from 'vue';
import InfoTooltip from '@/components/shared/InfoTooltip.vue';
import SegmentedControl, { type SegmentedOption } from '@/components/shared/SegmentedControl.vue';
import {
  RevealOrder,
  type RevealRulesDto,
  RevealTargetMode,
  ShowWordStructure,
} from '@/types/game';
import { simulateSampleReveal } from '@/utils/ruleVisualizers';

const props = withDefaults(
  defineProps<{
    reveals: RevealRulesDto;
    songDurationSeconds?: number;
    disabled: boolean;
  }>(),
  {
    songDurationSeconds: 60,
  },
);

const emit = defineEmits<{
  update: [patch: Partial<RevealRulesDto>];
}>();

const WORD_STRUCTURE_OPTIONS: readonly SegmentedOption<ShowWordStructure>[] = [
  { value: ShowWordStructure.SpacesAndPunctuation, label: 'Spaces & Punct.' },
  { value: ShowWordStructure.WordLengthsOnly, label: 'Spaces Only' },
  { value: ShowWordStructure.HiddenBoundaries, label: 'Hidden' },
];

const previewSeconds = ref(Math.round(props.songDurationSeconds / 2));

watch(
  () => props.songDurationSeconds,
  (next) => {
    if (previewSeconds.value > next) {
      previewSeconds.value = next;
    }
  },
);

const preview = computed(() =>
  simulateSampleReveal(props.reveals, props.songDurationSeconds, previewSeconds.value),
);
</script>

<template>
  <section class="ms-card p-3.5 md:p-4 h-full flex flex-col gap-3">
    <h3 class="text-sm font-bold mb-0 text-info inline-flex items-center gap-1.5">
      <Type :size="15" aria-hidden="true" />
      <span>Letter Reveals</span>
    </h3>

    <div class="ms-subcard p-2.5 flex flex-col gap-2" data-testid="reveal-rules-preview">
      <div class="flex justify-between items-center text-[0.7rem] text-ink-muted">
        <span class="font-semibold text-ink">Sample Track Preview</span>
        <span class="cp-mono">{{ preview.revealedCount }}/{{ preview.totalCount }} letters</span>
      </div>
      <div class="flex flex-col gap-1 py-1 px-2 rounded bg-canvas/80 border border-white/10">
        <div class="cp-mono text-xs sm:text-sm tracking-[0.14em] text-white break-words">
          {{ preview.titleMask }}
        </div>
        <div class="cp-mono text-[0.72rem] tracking-[0.12em] text-ink-muted break-words">
          {{ preview.artistMask }}
        </div>
      </div>
      <div class="flex items-center gap-2">
        <span class="cp-mono text-[0.68rem] text-ink-muted w-7 shrink-0">{{ previewSeconds }}s</span>
        <input
          v-model.number="previewSeconds"
          type="range"
          min="0"
          :max="songDurationSeconds"
          step="1"
          aria-label="Preview elapsed song time in seconds"
          class="w-full accent-info"
          data-testid="reveal-preview-scrubber"
        />
        <span class="cp-mono text-[0.68rem] text-ink-muted shrink-0">{{ songDurationSeconds }}s</span>
      </div>
    </div>

    <div class="grid grid-cols-1 sm:grid-cols-2 gap-2.5">
      <div>
        <div class="inline-flex items-center mb-1">
          <label for="ruleMaxRevealPercent" class="text-xs text-ink-muted">Max Reveal (%)</label>
          <InfoTooltip label="Max Reveal" text="Maximum share of letters that will ever be shown before the song ends. Set to 0% for audio-only mode with no hints." />
        </div>
        <input
          id="ruleMaxRevealPercent"
          type="number"
          class="ms-input ms-input-sm"
          min="0"
          max="100"
          step="5"
          :value="reveals.maxRevealPercent"
          :disabled="disabled"
          @input="emit('update', { maxRevealPercent: Number(($event.target as HTMLInputElement).value) })"
        />
      </div>

      <div>
        <div class="flex justify-between items-center mb-1 gap-2">
          <div class="inline-flex items-center">
            <label for="ruleStartDelaySeconds" class="text-xs text-ink-muted mb-0">Start Delay (s)</label>
            <InfoTooltip label="Start Delay" text="Seconds to wait after the song starts before revealing the first letter. Check Off to reveal letters immediately at 0s." />
          </div>
          <label class="inline-flex items-center gap-1.5 text-xs text-ink-muted cursor-pointer shrink-0" for="ruleStartDelayOff">
            <input
              id="ruleStartDelayOff"
              class="ms-checkbox"
              type="checkbox"
              :checked="reveals.initialSilenceSeconds === 0"
              :disabled="disabled"
              @change="emit('update', { initialSilenceSeconds: ($event.target as HTMLInputElement).checked ? 0 : 8 })"
            />
            <span>Off</span>
          </label>
        </div>
        <input
          v-if="reveals.initialSilenceSeconds > 0"
          id="ruleStartDelaySeconds"
          type="number"
          class="ms-input ms-input-sm"
          min="1"
          max="60"
          step="1"
          :value="reveals.initialSilenceSeconds"
          :disabled="disabled"
          @input="emit('update', { initialSilenceSeconds: Math.max(1, Math.min(60, Number(($event.target as HTMLInputElement).value) || 1)) })"
        />
        <div
          v-else
          class="ms-input ms-input-sm text-ink-muted opacity-75"
        >
          0s &mdash; Reveal immediately
        </div>
      </div>

      <div class="sm:col-span-2">
        <div class="inline-flex items-center mb-1">
          <label for="ruleFinalRevealBuffer" class="text-xs text-ink-muted">Final Reveal Buffer (s)</label>
          <InfoTooltip label="Final Reveal Buffer" text="Seconds before the song ends when the final scheduled letter finishes revealing." />
        </div>
        <input
          id="ruleFinalRevealBuffer"
          type="number"
          class="ms-input ms-input-sm"
          min="0"
          max="30"
          step="1"
          :value="reveals.finalRevealBufferSeconds"
          :disabled="disabled"
          @input="emit('update', { finalRevealBufferSeconds: Number(($event.target as HTMLInputElement).value) })"
        />
      </div>

      <div>
        <div class="inline-flex items-center mb-1">
          <label for="ruleRevealOrder" class="text-xs text-ink-muted">Reveal Order</label>
          <InfoTooltip label="Reveal Order" text="Chooses which letters appear first: rare letters, common letters, random order, first letters of words, or left to right." />
        </div>
        <select
          id="ruleRevealOrder"
          class="ms-select ms-select-sm"
          :value="reveals.revealOrder"
          :disabled="disabled"
          @change="emit('update', { revealOrder: Number(($event.target as HTMLSelectElement).value) as RevealOrder })"
        >
          <option :value="RevealOrder.RareFirst">Rare letters first</option>
          <option :value="RevealOrder.CommonFirst">Common letters first</option>
          <option :value="RevealOrder.Random">Random</option>
          <option :value="RevealOrder.WordStartsFirst">Word starts first</option>
          <option :value="RevealOrder.LeftToRight">Left to right</option>
        </select>
      </div>

      <div>
        <div class="inline-flex items-center mb-1">
          <label for="ruleTargetMode" class="text-xs text-ink-muted">Target Mode</label>
          <InfoTooltip label="Target Mode" text="Controls which line(s) receive letter hints: one shared pool across Title and Artist, balanced separate pools, Title hints only, or Artist hints only." />
        </div>
        <select
          id="ruleTargetMode"
          class="ms-select ms-select-sm"
          :value="reveals.revealTargetMode"
          :disabled="disabled"
          @change="emit('update', { revealTargetMode: Number(($event.target as HTMLSelectElement).value) as RevealTargetMode })"
        >
          <option :value="RevealTargetMode.SharedBag">Shared bag</option>
          <option :value="RevealTargetMode.SeparateBalancedPools">Balanced pools</option>
          <option :value="RevealTargetMode.TitleOnly">Title only</option>
          <option :value="RevealTargetMode.ArtistOnly">Artist only</option>
        </select>
      </div>

      <div class="sm:col-span-2">
        <div class="inline-flex items-center mb-1">
          <span class="text-xs text-ink-muted">Word Structure</span>
          <InfoTooltip label="Word Structure" text="Controls whether blanks show spaces and punctuation, spaces only for word lengths, or hide word breaks completely." />
        </div>
        <div>
          <SegmentedControl
            :model-value="reveals.showWordStructure"
            :options="WORD_STRUCTURE_OPTIONS"
            ariaLabel="Word Structure"
            id-prefix="ruleWordStructure"
            :disabled="disabled"
            @update:model-value="emit('update', { showWordStructure: $event })"
          />
        </div>
      </div>
    </div>
  </section>
</template>
