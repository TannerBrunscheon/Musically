<script setup lang="ts">
import { AlertTriangle, Gamepad2, LogIn, Play, Shuffle } from '@lucide/vue';
import { computed, onMounted, shallowRef, watch } from 'vue';
import { useRoute } from 'vue-router';
import { PLAYER_DISPLAY_NAME_KEY, readSavedActiveRoom } from '@/composables/player/usePlayerGame';
import { useAuthStore } from '@/stores/useAuthStore';
import { fetchSuggestedGuestUsername, generateLocalMusicGuestName } from '@/utils/guestNames';
import { normalizeRoomCode } from '@/utils/sessionStorage';

defineProps<{
  joining: boolean;
  joinError: string | null;
}>();

const emit = defineEmits<{
  (e: 'join-room', payload: { roomCode: string; displayName: string }): void;
}>();

const route = useRoute();
const authStore = useAuthStore();

const roomCodeInput = shallowRef(
  typeof route.params.roomCode === 'string' ? normalizeRoomCode(route.params.roomCode) : '',
);
const isQrPrefilled = computed(
  () => typeof route.params.roomCode === 'string' && route.params.roomCode.trim().length > 0,
);
const displayNameInput = shallowRef('');
const nameEditedByUser = shallowRef(false);
const shufflingName = shallowRef(false);

watch(
  () => route.params.roomCode,
  (val) => {
    if (typeof val === 'string' && val.trim()) {
      roomCodeInput.value = normalizeRoomCode(val);
    }
  },
);

watch(
  () => authStore.displayName,
  (val) => {
    if (val && !nameEditedByUser.value) {
      displayNameInput.value = val;
    }
  },
);

onMounted(() => {
  const savedName = globalThis.localStorage?.getItem(PLAYER_DISPLAY_NAME_KEY);
  const hasSavedGuestName = Boolean(
    savedName && savedName.trim() && savedName.trim() !== 'Player',
  );

  if (!displayNameInput.value.trim()) {
    if (authStore.displayName) {
      displayNameInput.value = authStore.displayName;
    } else if (hasSavedGuestName && savedName) {
      displayNameInput.value = savedName;
    } else {
      displayNameInput.value = generateLocalMusicGuestName();
      void fetchSuggestedGuestUsername(roomCodeInput.value).then((suggested) => {
        if (!authStore.isAuthenticated && !nameEditedByUser.value) {
          displayNameInput.value = suggested;
        }
      });
    }
  }

  const routeCode =
    typeof route.params.roomCode === 'string' ? normalizeRoomCode(route.params.roomCode) : '';
  const activeSaved = readSavedActiveRoom();
  if (activeSaved && (!routeCode || routeCode === activeSaved.roomCode)) {
    roomCodeInput.value = activeSaved.roomCode;
    displayNameInput.value = activeSaved.displayName;
  }
});

async function handleShuffleGuestName(): Promise<void> {
  shufflingName.value = true;
  nameEditedByUser.value = false;
  try {
    displayNameInput.value = await fetchSuggestedGuestUsername(roomCodeInput.value);
  } finally {
    shufflingName.value = false;
  }
}

function handleSubmit(): void {
  emit('join-room', {
    roomCode: roomCodeInput.value,
    displayName: displayNameInput.value,
  });
}

function handleSignInToSave(): void {
  authStore.login(route.fullPath || '/play');
}
</script>

<template>
  <section class="ms-card p-4 sm:p-6 md:p-8 mx-auto my-2 max-w-lg w-full">
    <div class="text-center mb-4 md:mb-5">
      <div class="flex justify-center text-accent mb-2">
        <Gamepad2 :size="40" aria-hidden="true" />
      </div>
      <h1 class="text-2xl font-bold mb-1">Join a Game</h1>
      <p class="text-ink-muted text-sm mb-0">
        {{
          isQrPrefilled
            ? `Room ${roomCodeInput} pre-filled from link — confirm your name and hop in!`
            : 'Play immediately as a guest — no account needed.'
        }}
      </p>
    </div>

    <div v-if="joinError" class="ms-alert ms-alert-danger py-2 text-xs mb-3 flex items-center gap-2">
      <AlertTriangle :size="15" class="shrink-0" aria-hidden="true" />
      <span>{{ joinError }}</span>
    </div>

    <form class="flex flex-col gap-3" @submit.prevent="handleSubmit">
      <div>
        <label
          for="playerRoomCode"
          class="block text-xs uppercase text-ink-muted font-semibold mb-1.5"
        >
          Room Code
        </label>
        <input
          id="playerRoomCode"
          v-model="roomCodeInput"
          type="text"
          maxlength="12"
          required
          autocomplete="off"
          autocapitalize="characters"
          autocorrect="off"
          spellcheck="false"
          enterkeyhint="next"
          placeholder="ABCD"
          class="ms-input ms-input-lg ms-room-code uppercase"
        />
      </div>

      <div>
        <label
          for="playerDisplayName"
          class="block text-xs uppercase text-ink-muted font-semibold mb-1.5"
        >
          Your Username
        </label>
        <div class="flex items-stretch">
          <input
            id="playerDisplayName"
            v-model="displayNameInput"
            type="text"
            maxlength="40"
            required
            autocomplete="nickname"
            enterkeyhint="go"
            placeholder="e.g. VinylFox"
            class="ms-input ms-input-lg flex-1 min-w-0"
            :class="{ 'rounded-r-none border-r-0': !authStore.isAuthenticated }"
            @input="nameEditedByUser = true"
          />
          <button
            v-if="!authStore.isAuthenticated"
            type="button"
            class="ms-btn ms-btn-ghost rounded-l-none ms-touch-target shrink-0 px-3"
            title="Roll a random music username"
            aria-label="Roll a random music username"
            :disabled="shufflingName || joining"
            @click="handleShuffleGuestName"
          >
            <span v-if="shufflingName" class="ms-spinner w-4 h-4"></span>
            <Shuffle v-else :size="18" aria-hidden="true" />
          </button>
        </div>
        <div v-if="!authStore.isAuthenticated" class="text-xs text-ink-muted mt-1.5">
          Unique music-themed guest name generated for you — edit or shuffle anytime.
        </div>
      </div>

      <button
        type="submit"
        class="ms-btn ms-btn-lg ms-btn-accent mt-1 ms-touch-target w-full"
        :disabled="joining"
      >
        <span v-if="joining" class="ms-spinner w-4 h-4"></span>
        <Play v-else :size="18" aria-hidden="true" />
        <span>Join Room</span>
      </button>
    </form>

    <div
      v-if="!authStore.isAuthenticated"
      class="mt-4 pt-4 border-t border-white/10 text-center"
    >
      <p class="text-ink-muted text-xs mb-2">
        Want your solves and points tracked on your lifetime profile?
      </p>
      <button
        type="button"
        class="ms-btn ms-btn-sm ms-btn-outline-light ms-touch-target w-full"
        @click="handleSignInToSave"
      >
        <LogIn :size="15" aria-hidden="true" />
        <span>Sign in to Save Stats</span>
      </button>
    </div>
  </section>
</template>
