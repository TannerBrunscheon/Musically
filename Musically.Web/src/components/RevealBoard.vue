<script setup lang="ts">
import { computed } from 'vue';
import { splitMaskWords } from '@/utils/maskUtils';

const props = withDefaults(
  defineProps<{
    mask: string;
    label?: string;
    isPaused?: boolean;
    solved?: boolean;
    compact?: boolean;
  }>(),
  {
    label: 'Song title reveal board',
    isPaused: false,
    solved: false,
    compact: false,
  },
);

const words = computed(() => splitMaskWords(props.mask));

function isLetterOrDigit(char: string): boolean {
  return /^[\p{L}\p{N}]$/u.test(char);
}

function tileClass(char: string): string {
  if (char === '_') {
    return 'reveal-tile--hidden';
  }
  if (isLetterOrDigit(char)) {
    return 'reveal-tile--revealed';
  }
  return 'reveal-tile--punct';
}
</script>

<template>
  <div
    class="reveal-board"
    :class="{
      'reveal-board--compact': compact,
      'reveal-board--paused': isPaused,
      'reveal-board--solved': solved,
    }"
    role="region"
    :aria-label="label"
  >
    <template v-if="words.length > 0">
      <div v-for="(word, wordIdx) in words" :key="`${wordIdx}-${word.length}`" class="reveal-word">
        <span
          v-for="(char, charIdx) in word.split('')"
          :key="`${wordIdx}-${charIdx}`"
          class="reveal-tile"
          :class="tileClass(char)"
          :aria-hidden="char === '_'"
        >
          {{ char === '_' ? '' : char }}
        </span>
      </div>
    </template>
    <div v-else class="text-secondary small py-2">
      <i class="bi bi-vinyl me-2"></i>Preparing song board...
    </div>
  </div>
</template>
