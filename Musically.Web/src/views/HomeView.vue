<script setup lang="ts">
import { computed, shallowRef } from 'vue';
import { RouterLink, useRouter } from 'vue-router';
import { normalizeRoomCode } from '@/utils/sessionStorage';

const SLOT_COUNT = 6;
const slotIndices = [0, 1, 2, 3, 4, 5] as const;

const router = useRouter();
const roomCodeInput = shallowRef('');
const joinError = shallowRef<string | null>(null);
const inputFocused = shallowRef(false);

const codeChars = computed(() =>
  roomCodeInput.value
    .toUpperCase()
    .replace(/[^A-Z0-9]/g, '')
    .slice(0, SLOT_COUNT)
    .split(''),
);

function handleCodeInput(event: Event): void {
  const target = event.target as HTMLInputElement;
  const cleaned = target.value
    .toUpperCase()
    .replace(/[^A-Z0-9]/g, '')
    .slice(0, SLOT_COUNT);
  roomCodeInput.value = cleaned;
  target.value = cleaned;
  joinError.value = null;
}

function handleQuickJoin(): void {
  const normalized = normalizeRoomCode(roomCodeInput.value);
  if (!normalized) {
    joinError.value = 'Enter a room code to join.';
    return;
  }
  joinError.value = null;
  void router.push({ name: 'play', params: { roomCode: normalized } });
}
</script>

<template>
  <div class="my-auto mx-auto w-full max-w-3xl py-6 sm:py-10">
    <h1 class="cp-poster text-5xl sm:text-7xl text-white mb-4">
      Solve the Track Before<br class="hidden sm:inline" />
      the Board Fills.
    </h1>

    <p class="text-ink-muted text-base sm:text-lg max-w-xl mb-8 leading-relaxed">
      One host plays the music out loud. Everyone joins on their phone and races the live letter
      board.
    </p>

    <form class="flex flex-col items-start" @submit.prevent="handleQuickJoin">
      <label
        for="quickJoinRoomCode"
        class="block text-xs uppercase tracking-[0.14em] text-ink-muted font-bold mb-3"
      >
        Enter Room Code
      </label>

      <div class="flex flex-col sm:flex-row sm:items-stretch gap-3 w-full sm:w-auto">
        <div class="cp-code-group relative inline-flex items-center gap-1.5 sm:gap-2 self-start rounded-xl">
          <input
            id="quickJoinRoomCode"
            :value="roomCodeInput"
            type="text"
            maxlength="6"
            autocomplete="off"
            autocapitalize="characters"
            spellcheck="false"
            inputmode="text"
            aria-label="Enter Room Code"
            class="absolute inset-0 w-full h-full opacity-0 cursor-text z-10"
            @focus="inputFocused = true"
            @blur="inputFocused = false"
            @input="handleCodeInput"
          />

          <span
            v-for="idx in slotIndices"
            :key="idx"
            aria-hidden="true"
            class="cp-code-slot w-11 h-14 sm:w-13 sm:h-16 text-2xl sm:text-3xl"
            :class="{
              'cp-code-slot--filled': Boolean(codeChars[idx]),
              'cp-code-slot--active': inputFocused && idx === Math.min(codeChars.length, SLOT_COUNT - 1),
            }"
          >
            {{ codeChars[idx] ?? '' }}
          </span>
        </div>

        <button
          type="submit"
          class="cp-btn-accent cp-poster text-xl sm:text-2xl tracking-wider px-7 py-3.5 sm:py-0 self-start sm:self-stretch"
        >
          Join Room
        </button>
      </div>

      <div v-if="joinError" class="text-accent font-semibold text-sm mt-3" role="alert">
        {{ joinError }}
      </div>
    </form>

    <div
      class="mt-10 pt-5 border-t border-white/15 flex flex-wrap items-center gap-x-3 gap-y-2 text-sm text-ink-muted"
    >
      <span>Hosting tonight?</span>
      <RouterLink to="/host" class="text-white font-semibold no-underline hover:text-accent">
        Open Host Console
      </RouterLink>
      <span aria-hidden="true">&middot;</span>
      <RouterLink to="/leagues" class="text-ink-muted no-underline hover:text-white">
        Weekly Leagues
      </RouterLink>
      <span aria-hidden="true">&middot;</span>
      <RouterLink to="/profile" class="text-ink-muted no-underline hover:text-white">
        Profile
      </RouterLink>
    </div>
  </div>
</template>

<style scoped>
.cp-code-group:has(input:focus-visible) {
  outline: 2px solid var(--color-accent);
  outline-offset: 4px;
}

.cp-code-slot {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  background-color: var(--color-elevated);
  border: 2px solid rgb(255 255 255 / 0.22);
  border-radius: 10px;
  font-family: var(--font-mono);
  font-weight: 800;
  color: var(--color-ink);
  text-transform: uppercase;
  user-select: none;
}

@media (prefers-reduced-motion: no-preference) {
  .cp-code-slot {
    transition:
      background-color 120ms ease,
      border-color 120ms ease,
      box-shadow 120ms ease,
      transform 120ms ease;
  }
}

.cp-code-slot--active {
  border-color: var(--color-accent);
}

.cp-code-slot--filled {
  background-color: #ffffff;
  border-color: #ffffff;
  color: var(--color-canvas);
  box-shadow: 0 4px 0 var(--color-accent);
}

.cp-code-slot--filled.cp-code-slot--active {
  outline: 2px solid var(--color-accent-text);
  outline-offset: 2px;
}

@media (forced-colors: active) {
  .cp-code-slot {
    border: 2px solid CanvasText;
  }

  .cp-code-slot--active {
    border-color: Highlight;
    outline: 2px solid Highlight;
    outline-offset: 1px;
  }

  .cp-code-slot--filled {
    border-color: Highlight;
  }
}
</style>
