<script setup lang="ts">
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
  <div class="col-12 col-lg-6">
    <section class="ms-card p-3 p-md-4 h-100 d-flex flex-column gap-3">
      <h3 class="h6 fw-bold mb-0 text-info">
        <i class="bi bi-fonts me-1"></i>Letter Reveals
      </h3>

      <div class="row g-2">
        <div class="col-6">
          <label class="form-label small text-secondary mb-1">
            Max Reveal (%)
            <InfoTooltip label="Max Reveal" text="Maximum share of letters that will ever be shown before the song ends. Set to 0% for audio-only mode with no hints." />
          </label>
          <input
            type="number"
            class="form-control form-control-sm bg-dark text-light border-secondary"
            min="0"
            max="100"
            step="5"
            :value="reveals.maxRevealPercent"
            :disabled="disabled"
            @input="emit('update', { maxRevealPercent: Number(($event.target as HTMLInputElement).value) })"
          />
        </div>

        <div class="col-6">
          <div class="d-flex justify-content-between align-items-center mb-1 gap-2">
            <label class="form-label small text-secondary mb-0">
              Start Delay (s)
              <InfoTooltip label="Start Delay" text="Seconds to wait after the song starts before revealing the first letter. Check Off to reveal letters immediately at 0s." />
            </label>
            <div class="form-check form-check-inline mb-0 me-0">
              <input
                id="ruleStartDelayOff"
                class="form-check-input"
                type="checkbox"
                :checked="reveals.initialSilenceSeconds === 0"
                :disabled="disabled"
                @change="emit('update', { initialSilenceSeconds: ($event.target as HTMLInputElement).checked ? 0 : 8 })"
              />
              <label class="form-check-label small text-secondary" for="ruleStartDelayOff">
                Off
              </label>
            </div>
          </div>
          <input
            v-if="reveals.initialSilenceSeconds > 0"
            type="number"
            class="form-control form-control-sm bg-dark text-light border-secondary"
            min="1"
            max="60"
            step="1"
            :value="reveals.initialSilenceSeconds"
            :disabled="disabled"
            @input="emit('update', { initialSilenceSeconds: Math.max(1, Math.min(60, Number(($event.target as HTMLInputElement).value) || 1)) })"
          />
          <div
            v-else
            class="form-control form-control-sm bg-dark text-secondary border-secondary opacity-75"
          >
            0s &mdash; Reveal immediately
          </div>
        </div>

        <div class="col-12">
          <label class="form-label small text-secondary mb-1">
            Final Reveal Buffer (s)
            <InfoTooltip label="Final Reveal Buffer" text="Seconds before the song ends when the final scheduled letter finishes revealing." />
          </label>
          <input
            type="number"
            class="form-control form-control-sm bg-dark text-light border-secondary"
            min="0"
            max="30"
            step="1"
            :value="reveals.finalRevealBufferSeconds"
            :disabled="disabled"
            @input="emit('update', { finalRevealBufferSeconds: Number(($event.target as HTMLInputElement).value) })"
          />
        </div>

        <div class="col-12">
          <label class="form-label small text-secondary mb-1">
            Reveal Order
            <InfoTooltip label="Reveal Order" text="Chooses which letters appear first: rare letters, common letters, random order, first letters of words, or left to right." />
          </label>
          <select
            class="form-select form-select-sm bg-dark text-light border-secondary"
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

        <div class="col-6">
          <label class="form-label small text-secondary mb-1">
            Target Mode
            <InfoTooltip label="Target Mode" text="Controls which line(s) receive letter hints: one shared pool across Title and Artist, balanced separate pools, Title hints only, or Artist hints only." />
          </label>
          <select
            class="form-select form-select-sm bg-dark text-light border-secondary"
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

        <div class="col-6">
          <label class="form-label small text-secondary mb-1">
            Word Structure
            <InfoTooltip label="Word Structure" text="Controls whether blanks show spaces and punctuation, spaces only for word lengths, or hide word breaks completely." />
          </label>
          <select
            class="form-select form-select-sm bg-dark text-light border-secondary"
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
  </div>
</template>
