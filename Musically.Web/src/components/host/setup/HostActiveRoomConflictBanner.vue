<script setup lang="ts">
import type { ActiveHostConflict } from '@/composables/host/useHostRoomLifecycle';

defineProps<{
  conflict: ActiveHostConflict;
  busyAction: boolean;
}>();

const emit = defineEmits<{
  (e: 'open-room'): void;
  (e: 'replace-room'): void;
  (e: 'dismiss'): void;
}>();
</script>

<template>
  <div
    class="alert alert-warning border-warning-subtle bg-warning bg-opacity-10 text-light py-3 px-3 mb-3"
    role="alert"
    aria-live="polite"
  >
    <div class="d-flex justify-content-between align-items-start gap-2">
      <div>
        <div class="fw-bold d-flex align-items-center gap-2">
          <i class="bi bi-broadcast-pin text-warning"></i>
          <span>Active Room {{ conflict.roomCode }} Found</span>
        </div>
        <p class="small text-secondary mb-2 mt-1">
          {{ conflict.message }}
        </p>
      </div>
      <button
        type="button"
        class="btn-close btn-close-white btn-sm"
        aria-label="Dismiss active room conflict"
        :disabled="busyAction"
        @click="emit('dismiss')"
      ></button>
    </div>

    <div class="d-flex flex-wrap gap-2">
      <button
        type="button"
        class="btn btn-warning btn-sm fw-semibold text-dark"
        :disabled="busyAction"
        @click="emit('open-room')"
      >
        Open Room {{ conflict.roomCode }}
      </button>
      <button
        type="button"
        class="btn btn-outline-danger btn-sm fw-semibold"
        :disabled="busyAction"
        @click="emit('replace-room')"
      >
        <span v-if="busyAction" class="spinner-border spinner-border-sm me-1"></span>
        {{ conflict.payload ? 'End Existing Room & Create New' : `Close Room ${conflict.roomCode}` }}
      </button>
    </div>
  </div>
</template>
