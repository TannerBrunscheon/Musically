<script setup lang="ts">
import { ref } from 'vue';
import type { RoundThemeStateDto } from '@/types/game';

const props = withDefaults(
  defineProps<{
    themeState: RoundThemeStateDto | null;
    busy?: boolean;
  }>(),
  {
    busy: false,
  },
);

const emit = defineEmits<{
  (e: 'submit-guess', guessText: string): void;
}>();

const guessInput = ref('');

function handleSubmit(): void {
  const trimmed = guessInput.value.trim();
  if (!trimmed || props.busy) return;
  emit('submit-guess', trimmed);
  guessInput.value = '';
}
</script>

<template>
  <section
    v-if="themeState?.isThemeRound"
    class="ms-subcard p-3 d-flex flex-column gap-2"
    data-testid="player-theme-guess-card"
  >
    <div class="d-flex justify-content-between align-items-center gap-2">
      <span class="small fw-semibold text-warning text-uppercase">
        <i class="bi bi-question-diamond-fill me-1"></i>Theme Round
      </span>
      <span v-if="themeState.hasAnyWinner && !themeState.revealedThemeAnswer" class="badge text-bg-success">
        Theme Solved!
      </span>
    </div>

    <div
      v-if="themeState.revealedThemeAnswer"
      class="text-center py-1"
      data-testid="player-theme-revealed"
    >
      <div class="small text-secondary">Round Theme</div>
      <div class="fw-bold text-warning fs-5">{{ themeState.revealedThemeAnswer }}</div>
    </div>

    <div
      v-else-if="!themeState.guessesOpen"
      class="small text-secondary"
      data-testid="player-theme-closed"
    >
      <template v-if="themeState.hasAnyWinner">
        Theme Solved! Waiting for reveal.
      </template>
      <template v-else>
        Theme guesses are closed for this round.
      </template>
    </div>

    <div
      v-else-if="themeState.hasCallerGuessedCurrentSong"
      class="small text-info"
      data-testid="player-theme-already-guessed"
    >
      <i class="bi bi-check2-circle me-1"></i>Theme guess submitted for this song. Try again next song if not yet solved!
    </div>

    <form v-else class="d-flex gap-2" @submit.prevent="handleSubmit">
      <input
        v-model="guessInput"
        type="text"
        maxlength="80"
        class="form-control form-control-sm bg-dark text-light border-secondary"
        placeholder="Guess Round Theme..."
        aria-label="Guess Round Theme"
        :disabled="busy"
      />
      <button
        type="submit"
        class="btn btn-sm btn-warning text-dark fw-semibold flex-shrink-0"
        :disabled="busy || !guessInput.trim()"
      >
        Guess
      </button>
    </form>
  </section>
</template>
