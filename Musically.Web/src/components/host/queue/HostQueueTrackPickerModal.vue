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
    <div class="flex gap-2 mb-2">
      <input
        :value="query"
        type="search"
        :aria-label="placeholder"
        class="ms-input ms-input-sm flex-1 min-w-0"
        :placeholder="placeholder"
        @input="emit('update:query', ($event.target as HTMLInputElement).value)"
      />
      <button type="button" class="ms-btn ms-btn-sm ms-btn-ghost shrink-0" @click="emit('close')">
        Cancel
      </button>
    </div>
    <div v-if="loading" class="text-xs text-ink-muted py-1">Searching playlist...</div>
    <div v-else-if="results.length === 0" class="text-xs text-ink-muted py-1">
      No unused tracks remaining in this round's playlist.
    </div>
    <div v-else class="ms-picker-results flex flex-col gap-1">
      <button
        v-for="option in results"
        :key="option.trackId"
        type="button"
        class="ms-picker-option"
        :disabled="busy"
        @click="emit('select', option)"
      >
        <span class="min-w-0 truncate">
          <span class="font-semibold text-ink">{{ option.cleanTitle }}</span>
          <span class="text-ink-muted"> &mdash; {{ option.artistName }}</span>
        </span>
        <span
          class="text-xs shrink-0"
          :class="actionAccent ? 'text-accent' : 'text-ink-muted'"
        >
          {{ actionLabel }}
        </span>
      </button>
    </div>
  </div>
</template>

<style scoped>
.ms-picker-results {
  max-height: 14rem;
  overflow-y: auto;
}

.ms-picker-option {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 0.75rem;
  width: 100%;
  text-align: left;
  padding: 0.4rem 0.6rem;
  border-radius: 0.35rem;
  border: 1px solid rgb(255 255 255 / 0.1);
  background-color: rgb(255 255 255 / 0.02);
  color: var(--color-ink);
  font-size: 0.85rem;
  cursor: pointer;
}

@media (prefers-reduced-motion: no-preference) {
  .ms-picker-option {
    transition:
      background-color 120ms ease,
      border-color 120ms ease;
  }
}

.ms-picker-option:hover:not(:disabled) {
  background-color: rgb(255 255 255 / 0.08);
  border-color: var(--color-border-strong);
}

.ms-picker-option:focus-visible {
  outline: 2px solid var(--color-accent);
  outline-offset: 2px;
}
</style>
