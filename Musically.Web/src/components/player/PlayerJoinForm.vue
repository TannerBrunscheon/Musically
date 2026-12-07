<script setup lang="ts">
defineProps<{
  isAuthenticated: boolean;
  joining: boolean;
  shufflingName: boolean;
  joinError: string | null;
}>();

const emit = defineEmits<{
  (e: 'submit-join'): void;
  (e: 'shuffle-name'): void;
  (e: 'sign-in-save'): void;
  (e: 'name-edited'): void;
}>();

const roomCodeInput = defineModel<string>('roomCodeInput', { required: true });
const displayNameInput = defineModel<string>('displayNameInput', { required: true });
</script>

<template>
  <section class="ms-card p-4 p-md-5 mx-auto my-2" style="max-width: 34rem">
    <div class="text-center mb-4">
      <i class="bi bi-controller display-5 text-warning"></i>
      <h1 class="h3 fw-bold mt-2 mb-1">Join a Game</h1>
      <p class="text-secondary small mb-0">Play immediately as a guest — no account needed.</p>
    </div>

    <div v-if="joinError" class="alert alert-danger py-2 small">
      <i class="bi bi-exclamation-triangle-fill me-2"></i>{{ joinError }}
    </div>

    <form class="d-flex flex-column gap-3" @submit.prevent="emit('submit-join')">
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
            placeholder="e.g. VinylFox"
            class="form-control bg-dark text-light border-secondary"
            @input="emit('name-edited')"
          />
          <button
            v-if="!isAuthenticated"
            type="button"
            class="btn btn-outline-secondary"
            title="Roll a random music username"
            :disabled="shufflingName || joining"
            @click="emit('shuffle-name')"
          >
            <span v-if="shufflingName" class="spinner-border spinner-border-sm"></span>
            <i v-else class="bi bi-shuffle"></i>
          </button>
        </div>
        <div v-if="!isAuthenticated" class="form-text text-secondary">
          Unique music-themed guest name generated for you — edit or shuffle anytime.
        </div>
      </div>

      <button type="submit" class="btn btn-warning btn-lg fw-bold text-dark mt-1" :disabled="joining">
        <span v-if="joining" class="spinner-border spinner-border-sm me-2"></span>
        <i v-else class="bi bi-play-fill me-1"></i>Join Room
      </button>
    </form>

    <div
      v-if="!isAuthenticated"
      class="mt-4 pt-3 border-top border-secondary-subtle text-center"
    >
      <p class="text-secondary small mb-2">
        Want your solves and points tracked on your lifetime profile?
      </p>
      <button type="button" class="btn btn-sm btn-outline-light" @click="emit('sign-in-save')">
        <i class="bi bi-box-arrow-in-right me-1"></i>Sign in to Save Stats
      </button>
    </div>
  </section>
</template>
