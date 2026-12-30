<script setup lang="ts" generic="T extends string | number">
export interface SegmentedOption<TValue extends string | number = string | number> {
  value: TValue;
  label: string;
  description?: string;
  disabled?: boolean;
}

const props = withDefaults(
  defineProps<{
    modelValue: T;
    options: readonly SegmentedOption<T>[];
    ariaLabel: string;
    disabled?: boolean;
    idPrefix?: string;
    size?: 'sm' | 'md';
  }>(),
  {
    disabled: false,
    idPrefix: undefined,
    size: 'sm',
  },
);

const emit = defineEmits<{
  'update:modelValue': [value: T];
}>();

function selectOption(option: SegmentedOption<T>): void {
  if (props.disabled || option.disabled || props.modelValue === option.value) {
    return;
  }
  emit('update:modelValue', option.value);
}
</script>

<template>
  <div
    class="inline-flex flex-wrap gap-1 rounded-lg bg-canvas/80 border border-white/15 p-1"
    role="group"
    :aria-label="ariaLabel"
  >
    <button
      v-for="(option, index) in options"
      :key="String(option.value)"
      :id="idPrefix ? `${idPrefix}-${index}` : undefined"
      type="button"
      class="rounded-md transition-colors cursor-pointer disabled:opacity-50 disabled:cursor-not-allowed focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-accent"
      :class="[
        size === 'md' ? 'px-3.5 py-2 text-sm' : 'px-2.5 py-1 text-xs',
        modelValue === option.value
          ? 'bg-accent text-white font-semibold shadow-sm'
          : 'text-ink-muted hover:text-ink hover:bg-white/5',
      ]"
      :aria-pressed="modelValue === option.value"
      :disabled="disabled || option.disabled"
      :title="option.description"
      @click="selectOption(option)"
    >
      {{ option.label }}
    </button>
  </div>
</template>
