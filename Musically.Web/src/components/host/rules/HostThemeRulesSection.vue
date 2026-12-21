<script setup lang="ts">
import InfoTooltip from '@/components/shared/InfoTooltip.vue';
import {
  ThemeRevealTiming,
  ThemeRewardType,
  type ThemeRulesDto,
} from '@/types/game';

const model = defineModel<ThemeRulesDto>({ required: true });

withDefaults(
  defineProps<{
    locked?: boolean;
    disabled?: boolean;
    rafflesEnabled?: boolean;
    idPrefix?: string;
  }>(),
  {
    locked: false,
    disabled: false,
    rafflesEnabled: true,
    idPrefix: 'themeRules',
  },
);

function updateField<K extends keyof ThemeRulesDto>(key: K, value: ThemeRulesDto[K]): void {
  model.value = { ...model.value, [key]: value };
}

function handleNumberInput(
  key: 'defaultBonusPoints' | 'defaultRaffleTickets',
  min: number,
  max: number,
  event: Event,
): void {
  const parsed = Number((event.target as HTMLInputElement).value);
  if (!Number.isFinite(parsed)) return;
  updateField(key, Math.max(min, Math.min(max, Math.round(parsed))));
}
</script>

<template>
  <section class="ms-subcard p-3" data-testid="host-theme-rules-section">
    <div class="d-flex justify-content-between align-items-center flex-wrap gap-2 mb-2">
      <div class="fw-semibold small text-light">
        <i class="bi bi-question-diamond-fill me-1 text-warning"></i>Theme Rounds &amp; Playlist Privacy
        <InfoTooltip
          label="Theme Rounds & Playlist Privacy"
          text="Hides playlist names from players/stage on non-Theme rounds and sets default rules for Theme Rounds."
        />
      </div>
      <span
        v-if="locked"
        class="badge bg-dark border border-secondary text-secondary"
        data-testid="theme-rules-locked-badge"
      >
        <i class="bi bi-lock-fill me-1"></i>Locked
      </span>
    </div>

    <div class="d-flex flex-column gap-3">
      <div class="row g-3">
        <div
          class="col-12"
          :class="model.revealTiming !== ThemeRevealTiming.OnSolve ? 'col-md-6' : ''"
        >
          <div class="form-check form-switch mb-0">
            <input
              :id="`${idPrefix}HidePlaylists`"
              type="checkbox"
              role="switch"
              class="form-check-input"
              :checked="model.hidePlaylistNames"
              :disabled="locked || disabled"
              @change="updateField('hidePlaylistNames', ($event.target as HTMLInputElement).checked)"
            />
            <label class="form-check-label small text-light" :for="`${idPrefix}HidePlaylists`">
              Hide Playlist Names from Players &amp; Stage
              <InfoTooltip
                label="Hide Playlist Names"
                text="Keeps round playlist names strictly Host-only on non-Theme rounds so playlists never spoil themes."
              />
            </label>
          </div>
        </div>

        <div
          v-if="model.revealTiming !== ThemeRevealTiming.OnSolve"
          class="col-12 col-md-6"
          data-testid="theme-rules-close-on-solve"
        >
          <div class="form-check form-switch mb-0">
            <input
              :id="`${idPrefix}CloseOnSolve`"
              type="checkbox"
              role="switch"
              class="form-check-input"
              :checked="model.closeThemeGuessesOnSolve"
              :disabled="locked || disabled"
              @change="
                updateField('closeThemeGuessesOnSolve', ($event.target as HTMLInputElement).checked)
              "
            />
            <label class="form-check-label small text-light" :for="`${idPrefix}CloseOnSolve`">
              Close Guesses When Solved
              <InfoTooltip
                label="Close Guesses When Solved"
                text="Under End of Round or Never reveal timing, closes the player guess box and shows 'Theme Solved!' as soon as the first winner is picked."
              />
            </label>
          </div>
        </div>
      </div>

      <div class="row g-3">

      <div class="col-12 col-md-4">
        <label :for="`${idPrefix}RevealTiming`" class="small text-secondary d-block mb-1">
          Default Reveal Timing
          <InfoTooltip
            label="Default Reveal Timing"
            text="Controls when the Stage Display reveals the winning theme answer."
          />
        </label>
        <select
          :id="`${idPrefix}RevealTiming`"
          class="form-select form-select-sm bg-dark text-light border-secondary"
          :value="model.revealTiming"
          :disabled="locked || disabled"
          @change="
            updateField(
              'revealTiming',
              Number(($event.target as HTMLSelectElement).value) as ThemeRevealTiming,
            )
          "
        >
          <option :value="ThemeRevealTiming.OnSolve">On Solve (Immediate)</option>
          <option :value="ThemeRevealTiming.EndOfRound">End of Round</option>
          <option :value="ThemeRevealTiming.Never">Never (Host Announces)</option>
        </select>
      </div>

      <div class="col-12 col-md-4">
        <label :for="`${idPrefix}RewardType`" class="small text-secondary d-block mb-1">
          Default Winner Reward
          <InfoTooltip
            label="Default Winner Reward"
            text="Choose whether Theme winners earn Bonus Points (added on top of Relative scoring) or Drink Raffle Tickets."
          />
        </label>
        <select
          :id="`${idPrefix}RewardType`"
          class="form-select form-select-sm bg-dark text-light border-secondary"
          :value="model.defaultRewardType"
          :disabled="locked || disabled"
          @change="
            updateField(
              'defaultRewardType',
              Number(($event.target as HTMLSelectElement).value) as ThemeRewardType,
            )
          "
        >
          <option :value="ThemeRewardType.BonusPoints">Bonus Points</option>
          <option :value="ThemeRewardType.RaffleTickets" :disabled="!rafflesEnabled">
            Raffle Tickets{{ !rafflesEnabled ? ' (Raffles Off)' : '' }}
          </option>
        </select>
      </div>

      <div v-if="model.defaultRewardType === ThemeRewardType.BonusPoints" class="col-12 col-md-4">
        <label :for="`${idPrefix}BonusPoints`" class="small text-secondary d-block mb-1">
          Default Bonus Points
          <InfoTooltip
            label="Default Bonus Points"
            text="Points awarded to each winning guess (50–5000). Added on top of the 1,000-pt Relative round rollup."
          />
        </label>
        <input
          :id="`${idPrefix}BonusPoints`"
          type="number"
          min="50"
          max="5000"
          step="50"
          class="form-control form-control-sm bg-dark text-light border-secondary font-monospace"
          :value="model.defaultBonusPoints"
          :disabled="locked || disabled"
          @input="handleNumberInput('defaultBonusPoints', 50, 5000, $event)"
        />
      </div>

      <div v-else class="col-12 col-md-4">
        <label :for="`${idPrefix}RaffleTickets`" class="small text-secondary d-block mb-1">
          Default Raffle Tickets
          <InfoTooltip
            label="Default Raffle Tickets"
            text="Number of raffle tickets minted for the winning player (1–10)."
          />
        </label>
        <input
          :id="`${idPrefix}RaffleTickets`"
          type="number"
          min="1"
          max="10"
          step="1"
          class="form-control form-control-sm bg-dark text-light border-secondary font-monospace"
          :value="model.defaultRaffleTickets"
          :disabled="locked || disabled"
          @input="handleNumberInput('defaultRaffleTickets', 1, 10, $event)"
        />
      </div>
      </div>
    </div>
  </section>
</template>
