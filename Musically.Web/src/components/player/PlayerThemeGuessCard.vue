<script setup lang="ts">
import { CheckCircle2, HelpCircle } from '@lucide/vue';
import { shallowRef } from 'vue';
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

const guessInput = shallowRef('');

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
    class="ms-subcard p-3 flex flex-col gap-2"
    data-testid="player-theme-guess-card"
  >
    <div class="flex justify-between items-center gap-2">
      <span class="text-xs font-semibold text-accent uppercase inline-flex items-center gap-1">
        <HelpCircle :size="14" aria-hidden="true" />
        <span>Theme Round</span>
      </span>
      <span v-if="themeState.hasAnyWinner && !themeState.revealedThemeAnswer" class="ms-badge ms-badge-success">
        Theme Solved!
      </span>
    </div>

    <div
      v-if="themeState.revealedThemeAnswer"
      class="text-center py-1"
      data-testid="player-theme-revealed"
    >
      <div class="text-xs text-ink-muted">Round Theme</div>
      <div class="font-bold text-accent text-lg">{{ themeState.revealedThemeAnswer }}</div>
    </div>

    <div
      v-else-if="!themeState.guessesOpen"
      class="text-xs text-ink-muted"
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
      class="text-xs text-info inline-flex items-center gap-1"
      data-testid="player-theme-already-guessed"
    >
      <CheckCircle2 :size="14" aria-hidden="true" />
      <span>Theme guess submitted for this song. Try again next song if not yet solved!</span>
    </div>

    <form v-else class="flex gap-2" @submit.prevent="handleSubmit">
      <input
        v-model="guessInput"
        type="text"
        maxlength="80"
        class="ms-input py-1 text-xs flex-1 min-w-0"
        placeholder="Guess Round Theme..."
        aria-label="Guess Round Theme"
        :disabled="busy"
      />
      <button
        type="submit"
        class="ms-btn ms-btn-sm ms-btn-accent shrink-0"
        :disabled="busy || !guessInput.trim()"
      >
        Guess
      </button>
    </form>
  </section>
</template>
