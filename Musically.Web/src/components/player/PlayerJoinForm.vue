<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue';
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

const roomCodeInput = ref(
  typeof route.params.roomCode === 'string' ? normalizeRoomCode(route.params.roomCode) : '',
);
const isQrPrefilled = computed(
  () => typeof route.params.roomCode === 'string' && route.params.roomCode.trim().length > 0,
);
const displayNameInput = ref('');
const nameEditedByUser = ref(false);
const shufflingName = ref(false);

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
  <section class="ms-card p-3 p-sm-4 p-md-5 mx-auto my-2" style="max-width: 34rem">
    <div class="text-center mb-3 mb-md-4">
      <i class="bi bi-controller display-6 display-md-5 text-warning"></i>
      <h1 class="h3 fw-bold mt-2 mb-1">Join a Game</h1>
      <p class="text-secondary small mb-0">
        {{
          isQrPrefilled
            ? `Room ${roomCodeInput} pre-filled from link — confirm your name and hop in!`
            : 'Play immediately as a guest — no account needed.'
        }}
      </p>
    </div>

    <div v-if="joinError" class="alert alert-danger py-2 small">
      <i class="bi bi-exclamation-triangle-fill me-2"></i>{{ joinError }}
    </div>

    <form class="d-flex flex-column gap-3" @submit.prevent="handleSubmit">
      <div>
        <label
          for="playerRoomCode"
          class="form-label small text-uppercase text-secondary fw-semibold"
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
          class="form-control form-control-lg bg-dark text-light border-secondary ms-room-code text-uppercase"
        />
      </div>

      <div>
        <label
          for="playerDisplayName"
          class="form-label small text-uppercase text-secondary fw-semibold"
        >
          Your Username
        </label>
        <div class="input-group input-group-lg">
          <input
            id="playerDisplayName"
            v-model="displayNameInput"
            type="text"
            maxlength="40"
            required
            autocomplete="nickname"
            enterkeyhint="go"
            placeholder="e.g. VinylFox"
            class="form-control bg-dark text-light border-secondary"
            @input="nameEditedByUser = true"
          />
          <button
            v-if="!authStore.isAuthenticated"
            type="button"
            class="btn btn-outline-secondary ms-touch-target"
            title="Roll a random music username"
            aria-label="Roll a random music username"
            :disabled="shufflingName || joining"
            @click="handleShuffleGuestName"
          >
            <span v-if="shufflingName" class="spinner-border spinner-border-sm"></span>
            <i v-else class="bi bi-shuffle"></i>
          </button>
        </div>
        <div v-if="!authStore.isAuthenticated" class="form-text text-secondary">
          Unique music-themed guest name generated for you — edit or shuffle anytime.
        </div>
      </div>

      <button
        type="submit"
        class="btn btn-warning btn-lg fw-bold text-dark mt-1 ms-touch-target w-100"
        :disabled="joining"
      >
        <span v-if="joining" class="spinner-border spinner-border-sm me-2"></span>
        <i v-else class="bi bi-play-fill me-1"></i>Join Room
      </button>
    </form>

    <div
      v-if="!authStore.isAuthenticated"
      class="mt-4 pt-3 border-top border-secondary-subtle text-center"
    >
      <p class="text-secondary small mb-2">
        Want your solves and points tracked on your lifetime profile?
      </p>
      <button
        type="button"
        class="btn btn-sm btn-outline-light ms-touch-target w-100"
        @click="handleSignInToSave"
      >
        <i class="bi bi-box-arrow-in-right me-1"></i>Sign in to Save Stats
      </button>
    </div>
  </section>
</template>
