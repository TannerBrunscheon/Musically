<script setup lang="ts">
import type { PlaylistTrackOptionDto } from '@/types/game';

defineProps<{
  query: string;
  results: PlaylistTrackOptionDto[];
  loading: boolean;
  busy: boolean;
  placeholder: string;
  actionLabel: string;
  actionAccent?: boolean;
}>();

const emit = defineEmits<{
  'update:query': [value: string];
  select: [track: PlaylistTrackOptionDto];
  close: [];
}>();
</script>

<template>
  <div @keydown.esc="emit('close')">
    <div class="d-flex gap-2 mb-2">
      <input
        :value="query"
        type="search"
        :aria-label="placeholder"
        class="form-control form-control-sm bg-dark text-light border-secondary"
        :placeholder="placeholder"
        @input="emit('update:query', ($event.target as HTMLInputElement).value)"
      />
      <button type="button" class="btn btn-sm ms-btn-ghost" @click="emit('close')">
        Cancel
      </button>
    </div>
    <div v-if="loading" class="small text-secondary py-1">Searching playlist...</div>
    <div v-else-if="results.length === 0" class="small text-secondary py-1">
      No unused tracks remaining in this round's playlist.
    </div>
    <div v-else class="ms-picker-results d-flex flex-column gap-1">
      <button
        v-for="option in results"
        :key="option.trackId"
        type="button"
        class="ms-picker-option"
        :disabled="busy"
        @click="emit('select', option)"
      >
        <span class="min-w-0 text-truncate">
          <span class="fw-semibold text-light">{{ option.cleanTitle }}</span>
          <span class="text-secondary"> &mdash; {{ option.artistName }}</span>
        </span>
        <span
          class="small flex-shrink-0"
          :class="actionAccent ? 'text-warning' : 'text-secondary'"
        >
          {{ actionLabel }}
        </span>
      </button>
    </div>
  </div>
</template>
