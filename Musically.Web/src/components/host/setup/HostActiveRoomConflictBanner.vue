<script setup lang="ts">
import { Radio, X } from '@lucide/vue';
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
    class="ms-alert ms-alert-warning text-ink p-3 mb-3"
    role="alert"
    aria-live="polite"
  >
    <div class="flex justify-between items-start gap-2">
      <div>
        <div class="font-bold flex items-center gap-2">
          <Radio :size="16" class="text-accent shrink-0" aria-hidden="true" />
          <span>Active Room {{ conflict.roomCode }} Found</span>
        </div>
        <p class="text-xs text-ink-muted mb-2 mt-1">
          {{ conflict.message }}
        </p>
      </div>
      <button
        type="button"
        class="ms-btn ms-btn-sm ms-btn-ghost p-1"
        aria-label="Dismiss active room conflict"
        :disabled="busyAction"
        @click="emit('dismiss')"
      >
        <X :size="15" aria-hidden="true" />
      </button>
    </div>

    <div class="flex flex-wrap gap-2">
      <button
        type="button"
        class="ms-btn ms-btn-sm ms-btn-accent"
        :disabled="busyAction"
        @click="emit('open-room')"
      >
        Open Room {{ conflict.roomCode }}
      </button>
      <button
        type="button"
        class="ms-btn ms-btn-sm ms-btn-outline-danger"
        :disabled="busyAction"
        @click="emit('replace-room')"
      >
        <span v-if="busyAction" class="ms-spinner w-3.5 h-3.5"></span>
        <span>{{ conflict.payload ? 'End Existing Room & Create New' : `Close Room ${conflict.roomCode}` }}</span>
      </button>
    </div>
  </div>
</template>
