<script setup lang="ts">
import { computed, shallowRef } from 'vue';

const props = withDefaults(
  defineProps<{
    modelValue: string;
    id?: string;
    ariaLabel?: string;
    maxLength?: number;
    enterKeyHint?: 'go' | 'next' | 'done' | 'send';
    required?: boolean;
    disabled?: boolean;
  }>(),
  {
    id: 'roomCodeInput',
    ariaLabel: 'Enter Room Code',
    maxLength: 6,
    enterKeyHint: undefined,
    required: false,
    disabled: false,
  },
);

const emit = defineEmits<{
  (e: 'update:modelValue', value: string): void;
  (e: 'focus', event: FocusEvent): void;
  (e: 'blur', event: FocusEvent): void;
}>();

const inputFocused = shallowRef(false);

const slotIndices = computed(() =>
  Array.from({ length: props.maxLength }, (_, index) => index),
);

const codeChars = computed(() =>
  props.modelValue
    .toUpperCase()
    .replace(/[^A-Z0-9]/g, '')
    .slice(0, props.maxLength)
    .split(''),
);

function handleInput(event: Event): void {
  const target = event.target as HTMLInputElement;
  const cleaned = target.value
    .toUpperCase()
    .replace(/[^A-Z0-9]/g, '')
    .slice(0, props.maxLength);
  target.value = cleaned;
  emit('update:modelValue', cleaned);
}

function handleFocus(event: FocusEvent): void {
  inputFocused.value = true;
  emit('focus', event);
}

function handleBlur(event: FocusEvent): void {
  inputFocused.value = false;
  emit('blur', event);
}
</script>

<template>
  <div class="cp-code-group relative inline-flex items-center gap-1.5 sm:gap-2 self-start rounded-xl">
    <input
      :id="id"
      :value="modelValue"
      type="text"
      :maxlength="maxLength"
      :required="required"
      :disabled="disabled"
      autocomplete="off"
      autocapitalize="characters"
      autocorrect="off"
      spellcheck="false"
      inputmode="text"
      :enterkeyhint="enterKeyHint"
      :aria-label="ariaLabel"
      class="absolute inset-0 w-full h-full opacity-0 cursor-text z-10 text-base disabled:cursor-not-allowed"
      @focus="handleFocus"
      @blur="handleBlur"
      @input="handleInput"
    />

    <span
      v-for="idx in slotIndices"
      :key="idx"
      aria-hidden="true"
      class="cp-code-slot w-11 h-14 sm:w-13 sm:h-16 text-2xl sm:text-3xl"
      :class="{
        'cp-code-slot--filled': Boolean(codeChars[idx]),
        'cp-code-slot--active': inputFocused && idx === Math.min(codeChars.length, maxLength - 1),
      }"
    >
      {{ codeChars[idx] ?? '' }}
    </span>
  </div>
</template>

<style scoped>
.cp-code-group:has(input:focus-visible) {
  outline: 2px solid var(--color-accent);
  outline-offset: 4px;
}

.cp-code-slot {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  background-color: var(--color-elevated);
  border: 2px solid rgb(255 255 255 / 0.22);
  border-radius: 10px;
  font-family: var(--font-mono);
  font-weight: 800;
  color: var(--color-ink);
  text-transform: uppercase;
  user-select: none;
}

@media (prefers-reduced-motion: no-preference) {
  .cp-code-slot {
    transition:
      background-color 120ms ease,
      border-color 120ms ease,
      box-shadow 120ms ease,
      transform 120ms ease;
  }
}

.cp-code-slot--active {
  border-color: var(--color-accent);
}

.cp-code-slot--filled {
  background-color: #ffffff;
  border-color: #ffffff;
  color: var(--color-canvas);
  box-shadow: 0 4px 0 var(--color-accent);
}

.cp-code-slot--filled.cp-code-slot--active {
  outline: 2px solid var(--color-accent-text);
  outline-offset: 2px;
}

@media (forced-colors: active) {
  .cp-code-slot {
    border: 2px solid CanvasText;
  }

  .cp-code-slot--active {
    border-color: Highlight;
    outline: 2px solid Highlight;
    outline-offset: 1px;
  }

  .cp-code-slot--filled {
    border-color: Highlight;
  }
}
</style>
