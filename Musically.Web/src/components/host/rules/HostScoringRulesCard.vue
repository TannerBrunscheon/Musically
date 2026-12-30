<script setup lang="ts">
import { Trophy } from '@lucide/vue';
import { computed } from 'vue';
import InfoTooltip from '@/components/shared/InfoTooltip.vue';
import { type ScoringRulesDto, ScoringMode } from '@/types/game';
import { DECAY_CURVE_OPTIONS, getDecayCurveDescription } from '@/utils/gameRulePresets';

const props = defineProps<{
  scoring: ScoringRulesDto;
  disabled: boolean;
}>();

const emit = defineEmits<{
  update: [patch: Partial<ScoringRulesDto>];
}>();

const activeDecayDescription = computed(() =>
  getDecayCurveDescription(props.scoring.decayCurve),
);
</script>

<template>
  <section class="ms-card p-3.5 md:p-4 h-full flex flex-col gap-3">
    <h3 class="text-sm font-bold mb-0 text-accent inline-flex items-center gap-1.5">
      <Trophy :size="15" aria-hidden="true" />
      <span>Scoring</span>
    </h3>

    <div class="grid grid-cols-1 sm:grid-cols-2 gap-2.5">
      <div class="sm:col-span-2">
        <div class="inline-flex items-center mb-1">
          <label for="ruleRollupMode" class="text-xs text-ink-muted font-semibold">Rollup Mode</label>
          <InfoTooltip label="Rollup Mode" text="Absolute adds up all round points directly. Relative awards the round winner a fixed target score and scales everyone else proportionally." />
        </div>
        <select
          id="ruleRollupMode"
          class="ms-select ms-select-sm"
          :value="scoring.scoringMode"
          :disabled="disabled"
          @change="emit('update', { scoringMode: Number(($event.target as HTMLSelectElement).value) as ScoringMode })"
        >
          <option :value="ScoringMode.Absolute">Absolute (sum round points)</option>
          <option :value="ScoringMode.Relative">Relative (round winners earn target pts)</option>
        </select>
      </div>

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

      <div v-if="scoring.scoringMode === ScoringMode.Relative" class="sm:col-span-2">
        <div class="inline-flex items-center mb-1">
          <label for="ruleRelativeRoundTarget" class="text-xs text-ink-muted">Round Winner Points</label>
          <InfoTooltip label="Round Winner Points" text="In Relative mode, whoever wins a round earns this many Game points (default 1,000). Everyone else earns a proportional share." />
        </div>
        <input
          id="ruleRelativeRoundTarget"
          type="number"
          class="ms-input ms-input-sm"
          min="100"
          max="10000"
          step="100"
          :value="scoring.relativeRoundTargetPoints"
          :disabled="disabled"
          @input="emit('update', { relativeRoundTargetPoints: Number(($event.target as HTMLInputElement).value) })"
        />
      </div>
    </div>
  </section>
</template>
