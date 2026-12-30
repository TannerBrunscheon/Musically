<script setup lang="ts">
import { AlertTriangle, Shuffle } from '@lucide/vue';
import { computed, onMounted, shallowRef, watch } from 'vue';
import { useRoute } from 'vue-router';
import RoomCodeInput from '@/components/shared/RoomCodeInput.vue';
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
  <section class="mx-auto my-4 sm:my-8 max-w-lg w-full">
    <div class="mb-6">
      <h1 class="cp-poster text-4xl sm:text-5xl text-white mb-2">Join a Game</h1>
      <p class="text-ink-muted text-sm sm:text-base mb-0">
        {{
          isQrPrefilled
            ? `Room ${roomCodeInput} ready. Confirm your name and jump in.`
            : 'No account needed.'
        }}
      </p>
    </div>

    <div v-if="joinError" class="ms-alert ms-alert-danger py-2 text-xs mb-4 flex items-center gap-2">
      <AlertTriangle :size="15" class="shrink-0" aria-hidden="true" />
      <span>{{ joinError }}</span>
    </div>

    <form class="flex flex-col gap-5" @submit.prevent="handleSubmit">
      <div>
        <label
          for="playerRoomCode"
          class="block text-xs uppercase tracking-[0.14em] text-ink-muted font-bold mb-2.5"
        >
          Room Code
        </label>
        <RoomCodeInput
          id="playerRoomCode"
          v-model="roomCodeInput"
          aria-label="Room Code"
          enter-key-hint="next"
          required
          :disabled="joining"
        />
      </div>

      <div>
        <label
          for="playerDisplayName"
          class="block text-xs uppercase tracking-[0.14em] text-ink-muted font-bold mb-2"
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
      </div>

      <button
        type="submit"
        class="cp-btn-accent cp-poster text-xl sm:text-2xl tracking-wider py-3 ms-touch-target w-full inline-flex items-center justify-center gap-2"
        :disabled="joining"
      >
        <span v-if="joining" class="ms-spinner w-4 h-4"></span>
        <span>Join Room</span>
      </button>
    </form>

    <div
      v-if="!authStore.isAuthenticated"
      class="mt-6 pt-5 border-t border-white/10"
    >
      <p class="text-ink-muted text-xs mb-3">
        Want your solves and points saved to your profile?
      </p>
      <button
        type="button"
        class="ms-btn ms-btn-sm ms-btn-outline-light ms-touch-target w-full"
        @click="handleSignInToSave"
      >
        Sign in to Save Stats
      </button>
    </div>
  </section>
</template>
