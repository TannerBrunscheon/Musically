<script setup lang="ts">
import { HelpCircle } from '@lucide/vue';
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
  <section class="ms-card p-3.5 md:p-4 flex flex-col gap-3" data-testid="host-theme-rules-section">
    <div class="flex justify-between items-center flex-wrap gap-2">
      <h3 class="text-sm font-bold mb-0 text-accent inline-flex items-center gap-1.5">
        <HelpCircle :size="15" aria-hidden="true" />
        <span>Theme Rounds &amp; Playlist Privacy</span>
        <InfoTooltip
          label="Theme Rounds & Playlist Privacy"
          text="Hides playlist names from players/stage on non-Theme rounds and sets default rules for Theme Rounds."
        />
      </h3>
    </div>

    <div class="flex flex-col gap-3">
      <div class="grid grid-cols-1 md:grid-cols-2 gap-3">
        <div
          class="inline-flex items-center gap-1"
          :class="model.revealTiming !== ThemeRevealTiming.OnSolve ? '' : 'md:col-span-2'"
        >
          <label class="inline-flex items-center gap-2 text-xs text-ink cursor-pointer" :for="`${idPrefix}HidePlaylists`">
            <input
              :id="`${idPrefix}HidePlaylists`"
              type="checkbox"
              switch
              role="switch"
              class="ms-switch"
              :checked="model.hidePlaylistNames"
              :disabled="locked || disabled"
              @change="updateField('hidePlaylistNames', ($event.target as HTMLInputElement).checked)"
            />
            <span>Hide Playlist Names from Players &amp; Stage</span>
          </label>
          <InfoTooltip
            label="Hide Playlist Names"
            text="Keeps round playlist names strictly Host-only on non-Theme rounds so playlists never spoil themes."
          />
        </div>

        <div
          v-if="model.revealTiming !== ThemeRevealTiming.OnSolve"
          class="inline-flex items-center gap-1"
          data-testid="theme-rules-close-on-solve"
        >
          <label class="inline-flex items-center gap-2 text-xs text-ink cursor-pointer" :for="`${idPrefix}CloseOnSolve`">
            <input
              :id="`${idPrefix}CloseOnSolve`"
              type="checkbox"
              switch
              role="switch"
              class="ms-switch"
              :checked="model.closeThemeGuessesOnSolve"
              :disabled="locked || disabled"
              @change="
                updateField('closeThemeGuessesOnSolve', ($event.target as HTMLInputElement).checked)
              "
            />
            <span>Close Guesses When Solved</span>
          </label>
          <InfoTooltip
            label="Close Guesses When Solved"
            text="Under End of Round or Never reveal timing, closes the player guess box and shows 'Theme Solved!' as soon as the first winner is picked."
          />
        </div>
      </div>

      <div class="grid grid-cols-1 md:grid-cols-3 gap-3">
        <div>
          <div class="inline-flex items-center mb-1">
            <label :for="`${idPrefix}RevealTiming`" class="text-xs text-ink-muted">
              Default Reveal Timing
            </label>
            <InfoTooltip
              label="Default Reveal Timing"
              text="Controls when the Stage Display reveals the winning theme answer."
            />
          </div>
          <select
            :id="`${idPrefix}RevealTiming`"
            class="ms-select ms-select-sm"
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

        <div>
          <div class="inline-flex items-center mb-1">
            <label :for="`${idPrefix}RewardType`" class="text-xs text-ink-muted">
              Default Winner Reward
            </label>
            <InfoTooltip
              label="Default Winner Reward"
              text="Choose whether Theme winners earn Bonus Points (added on top of Relative scoring) or Drink Raffle Tickets."
            />
          </div>
          <select
            :id="`${idPrefix}RewardType`"
            class="ms-select ms-select-sm"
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

        <div v-if="model.defaultRewardType === ThemeRewardType.BonusPoints">
          <div class="inline-flex items-center mb-1">
            <label :for="`${idPrefix}BonusPoints`" class="text-xs text-ink-muted">
              Default Bonus Points
            </label>
            <InfoTooltip
              label="Default Bonus Points"
              text="Points awarded to each winning guess (50–5000). Added on top of the 1,000-pt Relative round rollup."
            />
          </div>
          <input
            :id="`${idPrefix}BonusPoints`"
            type="number"
            min="50"
            max="5000"
            step="50"
            class="ms-input ms-input-sm font-mono"
            :value="model.defaultBonusPoints"
            :disabled="locked || disabled"
            @input="handleNumberInput('defaultBonusPoints', 50, 5000, $event)"
          />
        </div>

        <div v-else>
          <div class="inline-flex items-center mb-1">
            <label :for="`${idPrefix}RaffleTickets`" class="text-xs text-ink-muted">
              Default Raffle Tickets
            </label>
            <InfoTooltip
              label="Default Raffle Tickets"
              text="Number of raffle tickets minted for the winning player (1–10)."
            />
          </div>
          <input
            :id="`${idPrefix}RaffleTickets`"
            type="number"
            min="1"
            max="10"
            step="1"
            class="ms-input ms-input-sm font-mono"
            :value="model.defaultRaffleTickets"
            :disabled="locked || disabled"
            @input="handleNumberInput('defaultRaffleTickets', 1, 10, $event)"
          />
        </div>
      </div>
    </div>
  </section>
</template>
