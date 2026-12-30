<script setup lang="ts">
withDefaults(
  defineProps<{
    changeCount: number;
    busy?: boolean;
    ariaLabel?: string;
    saveLabel?: string;
    discardLabel?: string;
  }>(),
  {
    busy: false,
    ariaLabel: 'Unsaved changes',
    saveLabel: 'Save Changes',
    discardLabel: 'Discard',
  },
);

const emit = defineEmits<{
  save: [];
  discard: [];
}>();
</script>

<template>
  <div
    v-if="changeCount > 0"
    class="fixed bottom-0 right-0 m-3 md:m-4 z-30 ms-card border-accent p-3 shadow-lg flex items-center gap-3 flex-wrap"
    role="region"
    :aria-label="ariaLabel"
  >
    <div class="text-xs">
      <span class="font-bold text-accent">
        {{ changeCount }} unsaved change{{ changeCount === 1 ? '' : 's' }}
      </span>
    </div>
    <div class="flex items-center gap-2">
      <button
        type="button"
        class="ms-btn ms-btn-sm ms-btn-ghost"
        :disabled="busy"
        @click="emit('discard')"
      >
        {{ discardLabel }}
      </button>
      <button
        type="button"
        class="ms-btn ms-btn-sm ms-btn-accent px-3"
        :disabled="busy"
        @click="emit('save')"
      >
        <span v-if="busy" class="ms-spinner w-3.5 h-3.5"></span>
        <span>{{ saveLabel }}</span>
      </button>
    </div>
  </div>
</template>
