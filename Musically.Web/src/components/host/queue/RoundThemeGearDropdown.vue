<script setup lang="ts">
import { computed, shallowRef, useId, useTemplateRef } from 'vue';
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

const open = shallowRef(false);
const menuId = useId();
const menuRef = useTemplateRef<HTMLElement>('menuRef');
const anchorName = computed(() => `--ms-gear-${menuId.replace(/[^a-zA-Z0-9_-]/g, '')}`);

function handleToggle(event: Event): void {
  const toggleEvent = event as Event & { newState?: string };
  open.value = toggleEvent.newState === 'open';
}

function closeMenu(): void {
  const el = menuRef.value;
  if (el && typeof el.hidePopover === 'function') {
    try {
      el.hidePopover();
    } catch {
      // Ignore if already hidden or unsupported in jsdom/SSR.
    }
  }
  open.value = false;
}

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
      :popovertarget="menuId"
      :aria-expanded="open"
      :aria-controls="menuId"
      :style="{ anchorName }"
      :disabled="disabled"
    >
      <i class="bi bi-gear-fill" aria-hidden="true"></i>
      <span v-if="isThemeRound" class="ms-1 small fw-semibold">{{
        secretThemeAnswer || playlistName ? `Theme: ${secretThemeAnswer || playlistName}` : 'Theme'
      }}</span>
    </button>

    <div
      :id="menuId"
      ref="menuRef"
      popover="auto"
      class="ms-card ms-round-settings-popover border-secondary shadow-lg p-3"
      :style="{ positionAnchor: anchorName }"
      :data-testid="`round-theme-menu-${gameRoundNumber}`"
      @toggle="handleToggle"
    >
      <div class="d-flex flex-column gap-2">
        <div class="d-flex justify-content-between align-items-center">
          <span class="small fw-bold text-light">Round {{ gameRoundNumber }} Settings</span>
          <button
            type="button"
            class="btn-close btn-close-white btn-sm"
            aria-label="Close"
            @click="closeMenu"
          ></button>
        </div>

        <slot name="round-controls" :close="closeMenu"></slot>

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
            <i class="bi bi-lock-fill me-1" aria-hidden="true"></i>Locked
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

        <slot name="footer-actions" :close="closeMenu"></slot>
      </div>
    </div>
  </div>
</template>

<style scoped>
.ms-round-settings-popover {
  position: fixed;
  inset: auto;
  top: 50%;
  left: 50%;
  transform: translate(-50%, -50%);
  width: min(21rem, calc(100vw - 2rem));
  max-height: min(85dvh, 36rem);
  margin: 0;
  overflow-y: auto;
  color: #f8fafc;
}

.ms-round-settings-popover:not(:popover-open) {
  display: none;
}

@supports (position-area: bottom) {
  .ms-round-settings-popover {
    top: auto;
    left: auto;
    transform: none;
    min-width: 19rem;
    position-area: bottom span-left;
    margin-top: 0.35rem;
    position-try-fallbacks: flip-block, flip-inline;
  }
}
</style>
