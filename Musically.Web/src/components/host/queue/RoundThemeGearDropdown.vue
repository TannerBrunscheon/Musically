<script setup lang="ts">
import { ref } from 'vue';
import InfoTooltip from '@/components/shared/InfoTooltip.vue';
import {
  ThemeRevealTiming,
  ThemeRewardType,
  type RoundThemeConfigDto,
} from '@/types/game';

const props = withDefaults(
  defineProps<{
    gameRoundNumber: number;
    playlistName?: string | null;
    isThemeRound?: boolean;
    secretThemeAnswer?: string | null;
    revealTimingOverride?: ThemeRevealTiming | null;
    rewardTypeOverride?: ThemeRewardType | null;
    rafflesEnabled?: boolean;
    themeLocked?: boolean;
    disabled?: boolean;
  }>(),
  {
    playlistName: null,
    isThemeRound: false,
    secretThemeAnswer: null,
    revealTimingOverride: null,
    rewardTypeOverride: null,
    rafflesEnabled: true,
    themeLocked: false,
    disabled: false,
  },
);

const emit = defineEmits<{
  (e: 'update-theme-config', gameRoundNumber: number, config: RoundThemeConfigDto): void;
}>();

const open = ref(false);

function emitPatch(patch: Partial<RoundThemeConfigDto>): void {
  emit('update-theme-config', props.gameRoundNumber, {
    isThemeRound: patch.isThemeRound ?? props.isThemeRound,
    secretThemeAnswer:
      patch.secretThemeAnswer !== undefined ? patch.secretThemeAnswer : props.secretThemeAnswer,
    revealTimingOverride:
      patch.revealTimingOverride !== undefined
        ? patch.revealTimingOverride
        : props.revealTimingOverride,
    rewardTypeOverride:
      patch.rewardTypeOverride !== undefined ? patch.rewardTypeOverride : props.rewardTypeOverride,
  });
}

function handleTimingChange(event: Event): void {
  const val = (event.target as HTMLSelectElement).value;
  emitPatch({
    revealTimingOverride: val === '' ? null : (Number(val) as ThemeRevealTiming),
  });
}

function handleRewardChange(event: Event): void {
  const val = (event.target as HTMLSelectElement).value;
  emitPatch({
    rewardTypeOverride: val === '' ? null : (Number(val) as ThemeRewardType),
  });
}
</script>

<template>
  <div class="position-relative" :data-testid="`round-theme-gear-${gameRoundNumber}`">
    <button
      type="button"
      class="btn btn-sm ms-btn-ghost px-2 py-1"
      :class="isThemeRound ? 'text-warning' : 'text-secondary'"
      :title="isThemeRound ? 'Theme Round Settings (Active)' : 'Round Theme Settings'"
      :aria-expanded="open"
      :disabled="disabled"
      @click="open = !open"
    >
      <i class="bi bi-gear-fill"></i>
      <span v-if="isThemeRound" class="ms-1 small fw-semibold">{{
        secretThemeAnswer || playlistName ? `Theme: ${secretThemeAnswer || playlistName}` : 'Theme'
      }}</span>
    </button>

    <div
      v-if="open"
      class="position-absolute end-0 mt-1 p-3 ms-card border-secondary shadow-lg z-3 d-flex flex-column gap-2"
      style="min-width: 19rem"
      :data-testid="`round-theme-menu-${gameRoundNumber}`"
    >
      <div class="d-flex justify-content-between align-items-center">
        <span class="small fw-bold text-light">Round {{ gameRoundNumber }} Settings</span>
        <button
          type="button"
          class="btn-close btn-close-white btn-sm"
          aria-label="Close"
          @click="open = false"
        ></button>
      </div>

      <slot name="round-controls" :close="() => (open = false)"></slot>

      <hr class="border-secondary-subtle my-1" />

      <div class="d-flex justify-content-between align-items-center gap-2">
        <div class="form-check form-switch mb-0">
          <input
            :id="`roundThemeToggle-${gameRoundNumber}`"
            type="checkbox"
            role="switch"
            class="form-check-input"
            :checked="isThemeRound"
            :disabled="disabled || themeLocked"
            @change="emitPatch({ isThemeRound: ($event.target as HTMLInputElement).checked })"
          />
          <label class="form-check-label small text-light" :for="`roundThemeToggle-${gameRoundNumber}`">
            Theme Round
            <InfoTooltip
              label="Theme Round"
              text="Lets players submit 1 theme guess per song for Host-approved Bonus Points or Raffle Tickets. Locked once the round starts."
            />
          </label>
        </div>
        <span v-if="themeLocked" class="badge bg-dark border border-secondary text-secondary small">
          <i class="bi bi-lock-fill me-1"></i>Locked
        </span>
      </div>

      <template v-if="isThemeRound">
        <div>
          <label :for="`roundThemeAnswer-${gameRoundNumber}`" class="small text-secondary d-block mb-1">
            Secret Theme Answer
          </label>
          <input
            :id="`roundThemeAnswer-${gameRoundNumber}`"
            type="text"
            maxlength="80"
            class="form-control form-control-sm bg-dark text-light border-secondary"
            :placeholder="playlistName || 'Defaults to playlist name'"
            :value="secretThemeAnswer ?? ''"
            :disabled="disabled || themeLocked"
            @change="
              emitPatch({
                secretThemeAnswer: ($event.target as HTMLInputElement).value.trim() || null,
              })
            "
          />
        </div>

        <div>
          <label :for="`roundThemeTiming-${gameRoundNumber}`" class="small text-secondary d-block mb-1">
            Stage Reveal Timing
          </label>
          <select
            :id="`roundThemeTiming-${gameRoundNumber}`"
            class="form-select form-select-sm bg-dark text-light border-secondary"
            :value="revealTimingOverride ?? ''"
            :disabled="disabled || themeLocked"
            @change="handleTimingChange"
          >
            <option value="">Inherit Game Rules</option>
            <option :value="ThemeRevealTiming.OnSolve">On Solve</option>
            <option :value="ThemeRevealTiming.EndOfRound">End of Round</option>
            <option :value="ThemeRevealTiming.Never">Never</option>
          </select>
        </div>

        <div>
          <label :for="`roundThemeReward-${gameRoundNumber}`" class="small text-secondary d-block mb-1">
            Winner Reward
          </label>
          <select
            :id="`roundThemeReward-${gameRoundNumber}`"
            class="form-select form-select-sm bg-dark text-light border-secondary"
            :value="rewardTypeOverride ?? ''"
            :disabled="disabled || themeLocked"
            @change="handleRewardChange"
          >
            <option value="">Inherit Game Rules</option>
            <option :value="ThemeRewardType.BonusPoints">Bonus Points</option>
            <option :value="ThemeRewardType.RaffleTickets" :disabled="!rafflesEnabled">
              Raffle Tickets{{ !rafflesEnabled ? ' (Raffles Off)' : '' }}
            </option>
          </select>
        </div>
      </template>

      <slot name="footer-actions" :close="() => (open = false)"></slot>
    </div>
  </div>
</template>
