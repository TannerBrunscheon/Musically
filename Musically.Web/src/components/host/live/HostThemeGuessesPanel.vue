<script setup lang="ts">
import { HelpCircle, RotateCcw, Trophy, X } from '@lucide/vue';
import { computed, ref } from 'vue';
import {
  ThemeRevealTiming,
  ThemeRewardType,
  type RoundThemeStateDto,
  type ThemeGuessDto,
} from '@/types/game';

const props = withDefaults(
  defineProps<{
    guesses: readonly ThemeGuessDto[];
    themeState: RoundThemeStateDto | null;
    busy?: boolean;
  }>(),
  {
    busy: false,
  },
);

const emit = defineEmits<{
  (e: 'select-winner', guessId: string): void;
  (e: 'unselect-winner', guessId: string): void;
}>();

const dismissedIds = ref<Set<string>>(new Set());
const showDismissed = ref(false);

const orderedGuesses = computed(() =>
  props.guesses.toSorted(
    (a, b) => new Date(a.submittedAtUtc).getTime() - new Date(b.submittedAtUtc).getTime(),
  ),
);

const dismissedCount = computed(() =>
  orderedGuesses.value.filter((g) => !g.isWinner && dismissedIds.value.has(g.guessId)).length,
);

const visibleGuesses = computed(() =>
  showDismissed.value
    ? orderedGuesses.value
    : orderedGuesses.value.filter((g) => g.isWinner || !dismissedIds.value.has(g.guessId)),
);

function dismissGuess(guessId: string): void {
  const next = new Set(dismissedIds.value);
  next.add(guessId);
  dismissedIds.value = next;
}

function restoreGuess(guessId: string): void {
  const next = new Set(dismissedIds.value);
  next.delete(guessId);
  dismissedIds.value = next;
}

const timingLabel = computed(() => {
  switch (props.themeState?.effectiveRevealTiming) {
    case ThemeRevealTiming.OnSolve:
      return 'Reveals on solve';
    case ThemeRevealTiming.Never:
      return 'Hidden on stage';
    default:
      return 'Reveals end of round';
  }
});

const rewardLabel = computed(() => {
  if (!props.themeState) return '';
  return props.themeState.effectiveRewardType === ThemeRewardType.RaffleTickets
    ? `${props.themeState.effectiveRaffleTickets} raffle ticket${props.themeState.effectiveRaffleTickets === 1 ? '' : 's'}`
    : `+${props.themeState.effectiveBonusPoints} pts`;
});
</script>

<template>
  <section
    v-if="themeState?.isThemeRound"
    class="ms-card p-3 flex flex-col gap-2"
    data-testid="host-theme-guesses-panel"
  >
    <div class="flex justify-between items-center flex-wrap gap-2">
      <div>
        <h3 class="text-sm font-bold mb-0 inline-flex items-center gap-1.5">
          <HelpCircle :size="15" class="text-accent shrink-0" aria-hidden="true" />
          <span>Round Theme Guesses</span>
        </h3>
        <div class="text-xs text-ink-muted">
          Earliest first (FIFO) · {{ timingLabel }} · {{ rewardLabel }} · click multiple to award ties
        </div>
      </div>
      <div class="flex items-center gap-2">
        <button
          v-if="dismissedCount > 0"
          type="button"
          class="ms-btn ms-btn-sm ms-btn-ghost py-0.5 px-2 text-xs"
          data-testid="toggle-dismissed-theme-guesses"
          @click="showDismissed = !showDismissed"
        >
          {{ showDismissed ? 'Hide' : 'Show' }} dismissed ({{ dismissedCount }})
        </button>
        <span class="ms-badge ms-badge-muted">
          {{ visibleGuesses.length }} guess{{ visibleGuesses.length === 1 ? '' : 'es' }}
        </span>
      </div>
    </div>

    <div v-if="orderedGuesses.length === 0" class="text-xs text-ink-muted py-2 text-center">
      Waiting for players to submit theme guesses...
    </div>

    <div v-else-if="visibleGuesses.length === 0" class="text-xs text-ink-muted py-2 text-center">
      All submitted guesses have been dismissed.
    </div>

    <div v-else class="flex flex-col gap-2">
      <div
        v-for="(guess, index) in visibleGuesses"
        :key="guess.guessId"
        class="ms-subcard p-2.5 flex items-center justify-between gap-2 flex-wrap"
        :class="[
          guess.isWinner ? 'border-success' : '',
          !guess.isWinner && dismissedIds.has(guess.guessId) ? 'opacity-50' : '',
        ]"
        :data-testid="`theme-guess-row-${index}`"
      >
        <div class="min-w-0 flex-1">
          <div class="flex items-center gap-2 flex-wrap">
            <span class="ms-badge ms-badge-muted font-mono">
              #{{ index + 1 }} · S{{ guess.songNumber }}
            </span>
            <span class="font-semibold text-xs text-ink truncate">{{ guess.displayName }}</span>
            <span v-if="guess.teamName" class="ms-badge ms-badge-accent">
              {{ guess.teamName }}
            </span>
            <span v-if="guess.isWinner" class="ms-badge ms-badge-success">
              Winner
              <template v-if="guess.bonusPointsAwarded > 0">
                (+{{ guess.bonusPointsAwarded }})
              </template>
              <template v-else-if="guess.raffleTicketsAwarded > 0">
                ({{ guess.raffleTicketsAwarded }} tkt)
              </template>
            </span>
          </div>
          <div class="text-accent font-semibold mt-1 break-words">
            “{{ guess.guessText }}”
          </div>
        </div>

        <div class="flex items-center gap-2 shrink-0">
          <template v-if="!guess.isWinner">
            <button
              type="button"
              class="ms-btn ms-btn-sm ms-btn-accent"
              :disabled="busy"
              @click="emit('select-winner', guess.guessId)"
            >
              <Trophy :size="13" aria-hidden="true" />
              <span>Pick Winner</span>
            </button>
            <button
              v-if="dismissedIds.has(guess.guessId)"
              type="button"
              class="ms-btn ms-btn-sm ms-btn-ghost py-1 px-2"
              title="Restore guess"
              aria-label="Restore guess"
              @click="restoreGuess(guess.guessId)"
            >
              <RotateCcw :size="14" aria-hidden="true" />
            </button>
            <button
              v-else
              type="button"
              class="ms-btn ms-btn-sm ms-btn-ghost py-1 px-2"
              title="Dismiss wrong guess"
              aria-label="Dismiss wrong guess"
              :data-testid="`dismiss-theme-guess-${index}`"
              @click="dismissGuess(guess.guessId)"
            >
              <X :size="14" aria-hidden="true" />
            </button>
          </template>
          <button
            v-else-if="themeState.canUndoWinners"
            type="button"
            class="ms-btn ms-btn-sm ms-btn-ghost"
            :disabled="busy"
            @click="emit('unselect-winner', guess.guessId)"
          >
            <RotateCcw :size="13" aria-hidden="true" />
            <span>Undo</span>
          </button>
        </div>
      </div>
    </div>
  </section>
</template>
