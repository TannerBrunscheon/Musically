<script setup lang="ts">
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
  <div class="col-12 col-lg-6">
    <section class="ms-card p-3 p-md-4 h-100 d-flex flex-column gap-3">
      <h3 class="h6 fw-bold mb-0 text-warning">
        <i class="bi bi-trophy me-1"></i>Scoring
      </h3>

      <div class="row g-2">
        <div class="col-12">
          <label class="form-label small text-secondary fw-semibold mb-1">
            Rollup Mode
            <InfoTooltip label="Rollup Mode" text="Absolute adds up all round points directly. Relative awards the round winner a fixed target score and scales everyone else proportionally." />
          </label>
          <select
            class="form-select form-select-sm bg-dark text-light border-secondary"
            :value="scoring.scoringMode"
            :disabled="disabled"
            @change="emit('update', { scoringMode: Number(($event.target as HTMLSelectElement).value) as ScoringMode })"
          >
            <option :value="ScoringMode.Absolute">Absolute (sum round points)</option>
            <option :value="ScoringMode.Relative">Relative (round winners earn target pts)</option>
          </select>
        </div>

        <div class="col-12">
          <label class="form-label small text-secondary fw-semibold mb-1">
            Point Drop Curve
            <InfoTooltip label="Point Drop Curve" text="Controls how quickly available points shrink as the song plays." />
          </label>
          <select
            class="form-select form-select-sm bg-dark text-light border-secondary"
            :value="scoring.decayCurve"
            :disabled="disabled"
            @change="emit('update', { decayCurve: Number(($event.target as HTMLSelectElement).value) })"
          >
            <option v-for="curve in DECAY_CURVE_OPTIONS" :key="curve.value" :value="curve.value">
              {{ curve.label }}
            </option>
          </select>
          <div class="small text-secondary mt-1">{{ activeDecayDescription }}</div>
        </div>

        <div class="col-6">
          <label class="form-label small text-secondary mb-1">
            Max Points / Song
            <InfoTooltip label="Max Points / Song" text="Highest possible points for solving a song immediately at the start." />
          </label>
          <input
            type="number"
            class="form-control form-control-sm bg-dark text-light border-secondary"
            min="100"
            max="10000"
            step="50"
            :value="scoring.maxSongPoints"
            :disabled="disabled"
            @input="emit('update', { maxSongPoints: Number(($event.target as HTMLInputElement).value) })"
          />
        </div>

        <div class="col-6">
          <label class="form-label small text-secondary mb-1">
            Min Floor Points
            <InfoTooltip label="Min Floor Points" text="Lowest points a correct guess can earn near the end of a song. Set to 0 to allow zero-point late solves." />
          </label>
          <input
            type="number"
            class="form-control form-control-sm bg-dark text-light border-secondary"
            min="0"
            :max="scoring.maxSongPoints"
            step="25"
            :value="scoring.minFloorPoints"
            :disabled="disabled"
            @input="emit('update', { minFloorPoints: Number(($event.target as HTMLInputElement).value) })"
          />
        </div>

        <div class="col-6">
          <label class="form-label small text-secondary mb-1">
            Title Share (%)
            <InfoTooltip label="Title Share" text="How points split between song title and artist when both are required. 50% splits evenly. Ignored in single-target modes." />
          </label>
          <input
            type="number"
            class="form-control form-control-sm bg-dark text-light border-secondary"
            min="0"
            max="100"
            step="5"
            :value="scoring.titlePointSharePercent"
            :disabled="disabled"
            @input="emit('update', { titlePointSharePercent: Number(($event.target as HTMLInputElement).value) })"
          />
        </div>

        <div class="col-6">
          <label class="form-label small text-secondary mb-1">
            Wrong Guess Penalty
            <InfoTooltip label="Wrong Guess Penalty" text="Points subtracted each time a player submits a wrong guess. Player totals never drop below 0." />
          </label>
          <input
            type="number"
            class="form-control form-control-sm bg-dark text-light border-secondary"
            min="0"
            max="1000"
            step="10"
            :value="scoring.wrongGuessPenalty"
            :disabled="disabled"
            @input="emit('update', { wrongGuessPenalty: Number(($event.target as HTMLInputElement).value) })"
          />
        </div>

        <div v-if="scoring.scoringMode === ScoringMode.Relative" class="col-12">
          <label class="form-label small text-secondary mb-1">
            Round Winner Points
            <InfoTooltip label="Round Winner Points" text="In Relative mode, whoever wins a round earns this many Game points (default 1,000). Everyone else earns a proportional share." />
          </label>
          <input
            type="number"
            class="form-control form-control-sm bg-dark text-light border-secondary"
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
  </div>
</template>
