<script setup lang="ts">
import { Type } from '@lucide/vue';
import InfoTooltip from '@/components/shared/InfoTooltip.vue';
import {
  RevealOrder,
  type RevealRulesDto,
  RevealTargetMode,
  ShowWordStructure,
} from '@/types/game';

defineProps<{
  reveals: RevealRulesDto;
  disabled: boolean;
}>();

const emit = defineEmits<{
  update: [patch: Partial<RevealRulesDto>];
}>();
</script>

<template>
  <section class="ms-card p-3.5 md:p-4 h-full flex flex-col gap-3">
    <h3 class="text-sm font-bold mb-0 text-info inline-flex items-center gap-1.5">
      <Type :size="15" aria-hidden="true" />
      <span>Letter Reveals</span>
    </h3>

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

      <div class="sm:col-span-2">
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

      <div>
        <div class="inline-flex items-center mb-1">
          <label for="ruleWordStructure" class="text-xs text-ink-muted">Word Structure</label>
          <InfoTooltip label="Word Structure" text="Controls whether blanks show spaces and punctuation, spaces only for word lengths, or hide word breaks completely." />
        </div>
        <select
          id="ruleWordStructure"
          class="ms-select ms-select-sm"
          :value="reveals.showWordStructure"
          :disabled="disabled"
          @change="emit('update', { showWordStructure: Number(($event.target as HTMLSelectElement).value) as ShowWordStructure })"
        >
          <option :value="ShowWordStructure.SpacesAndPunctuation">Spaces &amp; punctuation</option>
          <option :value="ShowWordStructure.WordLengthsOnly">Word lengths only</option>
          <option :value="ShowWordStructure.HiddenBoundaries">Hidden boundaries</option>
        </select>
      </div>
    </div>
  </section>
</template>
