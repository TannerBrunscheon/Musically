<script setup lang="ts">
import { Lock, Settings, X } from '@lucide/vue';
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
  <div class="relative" :data-testid="`round-theme-gear-${gameRoundNumber}`">
    <button
      type="button"
      class="ms-btn ms-btn-sm ms-btn-ghost px-2 py-1"
      :class="isThemeRound ? 'text-accent' : 'text-ink-muted'"
      :title="isThemeRound ? 'Theme Round Settings (Active)' : 'Round Theme Settings'"
      :popovertarget="menuId"
      :aria-expanded="open"
      :aria-controls="menuId"
      :style="{ anchorName }"
      :disabled="disabled"
    >
      <Settings :size="14" aria-hidden="true" />
      <span v-if="isThemeRound" class="text-xs font-semibold">{{
        secretThemeAnswer || playlistName ? `Theme: ${secretThemeAnswer || playlistName}` : 'Theme'
      }}</span>
    </button>

    <div
      :id="menuId"
      ref="menuRef"
      popover="auto"
      class="ms-card ms-round-settings-popover border-white/20 shadow-lg p-3"
      :style="{ positionAnchor: anchorName }"
      :data-testid="`round-theme-menu-${gameRoundNumber}`"
      @toggle="handleToggle"
    >
      <div class="flex flex-col gap-2">
        <div class="flex justify-between items-center">
          <span class="text-xs font-bold text-ink">Round {{ gameRoundNumber }} Settings</span>
          <button
            type="button"
            class="ms-btn ms-btn-sm ms-btn-ghost p-1"
            aria-label="Close"
            @click="closeMenu"
          >
            <X :size="14" aria-hidden="true" />
          </button>
        </div>

        <slot name="round-controls" :close="closeMenu"></slot>

        <hr class="border-white/10 my-1" />

        <div class="flex justify-between items-center gap-2">
          <div class="inline-flex items-center gap-1">
            <label class="inline-flex items-center gap-2 text-xs text-ink cursor-pointer" :for="`roundThemeToggle-${gameRoundNumber}`">
              <input
                :id="`roundThemeToggle-${gameRoundNumber}`"
                type="checkbox"
                switch
                role="switch"
                class="ms-switch"
                :checked="isThemeRound"
                :disabled="disabled || themeLocked"
                @change="emitPatch({ isThemeRound: ($event.target as HTMLInputElement).checked })"
              />
              <span>Theme Round</span>
            </label>
            <InfoTooltip
              label="Theme Round"
              text="Lets players submit 1 theme guess per song for Host-approved Bonus Points or Raffle Tickets. Locked once the round starts."
            />
          </div>
          <span v-if="themeLocked" class="ms-badge ms-badge-muted">
            <Lock :size="10" aria-hidden="true" />
            <span>Locked</span>
          </span>
        </div>

        <template v-if="isThemeRound">
          <div>
            <label :for="`roundThemeAnswer-${gameRoundNumber}`" class="text-xs text-ink-muted block mb-1">
              Secret Theme Answer
            </label>
            <input
              :id="`roundThemeAnswer-${gameRoundNumber}`"
              type="text"
              maxlength="80"
              class="ms-input ms-input-sm"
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
            <label :for="`roundThemeTiming-${gameRoundNumber}`" class="text-xs text-ink-muted block mb-1">
              Stage Reveal Timing
            </label>
            <select
              :id="`roundThemeTiming-${gameRoundNumber}`"
              class="ms-select ms-select-sm"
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
            <label :for="`roundThemeReward-${gameRoundNumber}`" class="text-xs text-ink-muted block mb-1">
              Winner Reward
            </label>
            <select
              :id="`roundThemeReward-${gameRoundNumber}`"
              class="ms-select ms-select-sm"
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
  width: min(21rem, calc(100dvw - 2rem));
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
