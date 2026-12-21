<script setup lang="ts">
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
  [...props.guesses].sort(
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
    class="ms-card p-3 d-flex flex-column gap-2"
    data-testid="host-theme-guesses-panel"
  >
    <div class="d-flex justify-content-between align-items-center flex-wrap gap-2">
      <div>
        <h3 class="h6 fw-bold mb-0">
          <i class="bi bi-question-diamond-fill text-warning me-1"></i>Round Theme Guesses
        </h3>
        <div class="small text-secondary">
          Earliest first (FIFO) · {{ timingLabel }} · {{ rewardLabel }} · click multiple to award ties
        </div>
      </div>
      <div class="d-flex align-items-center gap-2">
        <button
          v-if="dismissedCount > 0"
          type="button"
          class="btn btn-sm ms-btn-ghost py-0 px-2 small"
          data-testid="toggle-dismissed-theme-guesses"
          @click="showDismissed = !showDismissed"
        >
          {{ showDismissed ? 'Hide' : 'Show' }} dismissed ({{ dismissedCount }})
        </button>
        <span class="badge bg-dark border border-secondary text-light">
          {{ visibleGuesses.length }} guess{{ visibleGuesses.length === 1 ? '' : 'es' }}
        </span>
      </div>
    </div>

    <div v-if="orderedGuesses.length === 0" class="small text-secondary py-2 text-center">
      Waiting for players to submit theme guesses...
    </div>

    <div v-else-if="visibleGuesses.length === 0" class="small text-secondary py-2 text-center">
      All submitted guesses have been dismissed.
    </div>

    <div v-else class="d-flex flex-column gap-2">
      <div
        v-for="(guess, index) in visibleGuesses"
        :key="guess.guessId"
        class="ms-subcard p-2 d-flex align-items-center justify-content-between gap-2 flex-wrap"
        :class="[
          guess.isWinner ? 'border-success' : '',
          !guess.isWinner && dismissedIds.has(guess.guessId) ? 'opacity-50' : '',
        ]"
        :data-testid="`theme-guess-row-${index}`"
      >
        <div class="min-w-0 flex-grow-1">
          <div class="d-flex align-items-center gap-2 flex-wrap">
            <span class="badge bg-dark border border-secondary text-secondary font-monospace">
              #{{ index + 1 }} · S{{ guess.songNumber }}
            </span>
            <span class="fw-semibold small text-light text-truncate">{{ guess.displayName }}</span>
            <span v-if="guess.teamName" class="badge bg-warning text-dark">
              {{ guess.teamName }}
            </span>
            <span v-if="guess.isWinner" class="badge text-bg-success">
              Winner
              <template v-if="guess.bonusPointsAwarded > 0">
                (+{{ guess.bonusPointsAwarded }})
              </template>
              <template v-else-if="guess.raffleTicketsAwarded > 0">
                ({{ guess.raffleTicketsAwarded }} tkt)
              </template>
            </span>
          </div>
          <div class="text-warning fw-semibold mt-1 text-break">
            “{{ guess.guessText }}”
          </div>
        </div>

        <div class="d-flex align-items-center gap-2 flex-shrink-0">
          <template v-if="!guess.isWinner">
            <button
              type="button"
              class="btn btn-sm btn-warning text-dark fw-semibold"
              :disabled="busy"
              @click="emit('select-winner', guess.guessId)"
            >
              <i class="bi bi-trophy-fill me-1"></i>Pick Winner
            </button>
            <button
              v-if="dismissedIds.has(guess.guessId)"
              type="button"
              class="btn btn-sm btn-outline-secondary py-1 px-2"
              title="Restore guess"
              aria-label="Restore guess"
              @click="restoreGuess(guess.guessId)"
            >
              <i class="bi bi-arrow-counterclockwise"></i>
            </button>
            <button
              v-else
              type="button"
              class="btn btn-sm btn-outline-secondary py-1 px-2"
              title="Dismiss wrong guess"
              aria-label="Dismiss wrong guess"
              :data-testid="`dismiss-theme-guess-${index}`"
              @click="dismissGuess(guess.guessId)"
            >
              <i class="bi bi-x-lg"></i>
            </button>
          </template>
          <button
            v-else-if="themeState.canUndoWinners"
            type="button"
            class="btn btn-sm btn-outline-secondary"
            :disabled="busy"
            @click="emit('unselect-winner', guess.guessId)"
          >
            <i class="bi bi-arrow-counterclockwise me-1"></i>Undo
          </button>
        </div>
      </div>
    </div>
  </section>
</template>
