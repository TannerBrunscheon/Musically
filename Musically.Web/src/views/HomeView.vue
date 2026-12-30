<script setup lang="ts">
import { shallowRef } from 'vue';
import { RouterLink, useRouter } from 'vue-router';
import RoomCodeInput from '@/components/shared/RoomCodeInput.vue';
import { normalizeRoomCode } from '@/utils/sessionStorage';

const router = useRouter();
const roomCodeInput = shallowRef('');
const joinError = shallowRef<string | null>(null);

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
        <RoomCodeInput
          id="quickJoinRoomCode"
          v-model="roomCodeInput"
          aria-label="Enter Room Code"
          @update:model-value="joinError = null"
        />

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
