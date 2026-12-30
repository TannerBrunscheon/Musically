<script setup lang="ts">
import { Trophy } from '@lucide/vue';
import { computed } from 'vue';
import InfoTooltip from '@/components/shared/InfoTooltip.vue';
import type { ScoringRulesDto } from '@/types/game';
import { DECAY_CURVE_OPTIONS, getDecayCurveDescription } from '@/utils/gameRulePresets';
import { buildDecaySparkline } from '@/utils/ruleVisualizers';

const props = withDefaults(
  defineProps<{
    scoring: ScoringRulesDto;
    songDurationSeconds?: number;
    disabled: boolean;
  }>(),
  {
    songDurationSeconds: 60,
  },
);

const emit = defineEmits<{
  update: [patch: Partial<ScoringRulesDto>];
}>();

const activeDecayDescription = computed(() =>
  getDecayCurveDescription(props.scoring.decayCurve),
);

const sparkline = computed(() =>
  buildDecaySparkline(props.scoring, props.songDurationSeconds),
);
</script>

<template>
  <section class="ms-card p-3.5 md:p-4 h-full flex flex-col gap-3">
    <h3 class="text-sm font-bold mb-0 text-accent inline-flex items-center gap-1.5">
      <Trophy :size="15" aria-hidden="true" />
      <span>Scoring</span>
    </h3>

    <div class="ms-subcard p-2.5 flex flex-col gap-1.5" data-testid="scoring-decay-sparkline">
      <div class="flex justify-between items-center text-[0.7rem] text-ink-muted">
        <span class="font-semibold text-ink">Point Decay Preview</span>
        <span class="cp-mono">
          {{ sparkline.startPoints }} &rarr; {{ sparkline.endPoints }} pts
        </span>
      </div>
      <svg
        viewBox="0 0 260 64"
        class="w-full h-16 overflow-visible"
        role="img"
        :aria-label="`Point decay curve from ${sparkline.startPoints} points at 0 seconds to ${sparkline.endPoints} points at ${songDurationSeconds} seconds`"
      >
        <line x1="6" y1="58" x2="254" y2="58" stroke="rgb(255 255 255 / 0.12)" stroke-width="1" />
        <line x1="6" y1="6" x2="254" y2="6" stroke="rgb(255 255 255 / 0.08)" stroke-dasharray="3 3" stroke-width="1" />
        <path :d="sparkline.areaPath" fill="color-mix(in srgb, var(--color-accent) 18%, transparent)" />
        <polyline
          :points="sparkline.polyline"
          fill="none"
          stroke="var(--color-accent)"
          stroke-width="2.25"
          stroke-linejoin="round"
          stroke-linecap="round"
        />
      </svg>
      <div class="flex justify-between text-[0.68rem] text-ink-muted cp-mono">
        <span>0s</span>
        <span>{{ Math.round(songDurationSeconds / 2) }}s ({{ sparkline.midPoints }} pts)</span>
        <span>{{ songDurationSeconds }}s</span>
      </div>
    </div>

    <div class="grid grid-cols-1 sm:grid-cols-2 gap-2.5">
      <div class="sm:col-span-2">
        <div class="inline-flex items-center mb-1">
          <label for="ruleDecayCurve" class="text-xs text-ink-muted font-semibold">Point Drop Curve</label>
          <InfoTooltip label="Point Drop Curve" text="Controls how quickly available points shrink as the song plays." />
        </div>
        <select
          id="ruleDecayCurve"
          class="ms-select ms-select-sm"
          :value="scoring.decayCurve"
          :disabled="disabled"
          @change="emit('update', { decayCurve: Number(($event.target as HTMLSelectElement).value) })"
        >
          <option v-for="curve in DECAY_CURVE_OPTIONS" :key="curve.value" :value="curve.value">
            {{ curve.label }}
          </option>
        </select>
        <div class="text-xs text-ink-muted mt-1">{{ activeDecayDescription }}</div>
      </div>

      <div>
        <div class="inline-flex items-center mb-1">
          <label for="ruleMaxSongPoints" class="text-xs text-ink-muted">Max Points / Song</label>
          <InfoTooltip label="Max Points / Song" text="Highest possible points for solving a song immediately at the start." />
        </div>
        <input
          id="ruleMaxSongPoints"
          type="number"
          class="ms-input ms-input-sm"
          min="100"
          max="10000"
          step="50"
          :value="scoring.maxSongPoints"
          :disabled="disabled"
          @input="emit('update', { maxSongPoints: Number(($event.target as HTMLInputElement).value) })"
        />
      </div>

      <div>
        <div class="inline-flex items-center mb-1">
          <label for="ruleMinFloorPoints" class="text-xs text-ink-muted">Min Floor Points</label>
          <InfoTooltip label="Min Floor Points" text="Lowest points a correct guess can earn near the end of a song. Set to 0 to allow zero-point late solves." />
        </div>
        <input
          id="ruleMinFloorPoints"
          type="number"
          class="ms-input ms-input-sm"
          min="0"
          :max="scoring.maxSongPoints"
          step="25"
          :value="scoring.minFloorPoints"
          :disabled="disabled"
          @input="emit('update', { minFloorPoints: Number(($event.target as HTMLInputElement).value) })"
        />
      </div>

      <div>
        <div class="inline-flex items-center mb-1">
          <label for="ruleTitlePointShare" class="text-xs text-ink-muted">Title Share (%)</label>
          <InfoTooltip label="Title Share" text="How points split between song title and artist when both are required. 50% splits evenly. Ignored in single-target modes." />
        </div>
        <input
          id="ruleTitlePointShare"
          type="number"
          class="ms-input ms-input-sm"
          min="0"
          max="100"
          step="5"
          :value="scoring.titlePointSharePercent"
          :disabled="disabled"
          @input="emit('update', { titlePointSharePercent: Number(($event.target as HTMLInputElement).value) })"
        />
      </div>

      <div>
        <div class="inline-flex items-center mb-1">
          <label for="ruleWrongGuessPenalty" class="text-xs text-ink-muted">Wrong Guess Penalty</label>
          <InfoTooltip label="Wrong Guess Penalty" text="Points subtracted each time a player submits a wrong guess. Player totals never drop below 0." />
        </div>
        <input
          id="ruleWrongGuessPenalty"
          type="number"
          class="ms-input ms-input-sm"
          min="0"
          max="1000"
          step="10"
          :value="scoring.wrongGuessPenalty"
          :disabled="disabled"
          @input="emit('update', { wrongGuessPenalty: Number(($event.target as HTMLInputElement).value) })"
        />
      </div>
    </div>
  </section>
</template>
