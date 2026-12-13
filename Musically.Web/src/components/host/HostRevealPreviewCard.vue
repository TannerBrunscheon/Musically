<script setup lang="ts">
import { computed } from 'vue';
import { buildHostRevealRow } from '@/utils/maskUtils';

const props = defineProps<{
  currentTitleMask: string;
  currentArtistMask: string;
  cleanTitle?: string;
  artistName?: string;
}>();

const rows = computed(() => [
  {
    key: 'title',
    label: 'Title',
    ariaLabel: 'Host preview of visible title letters',
    data: buildHostRevealRow(props.currentTitleMask, props.cleanTitle),
  },
  {
    key: 'artist',
    label: 'Artist',
    ariaLabel: 'Host preview of visible artist letters',
    data: buildHostRevealRow(props.currentArtistMask, props.artistName),
  },
]);
</script>

<template>
  <div class="ms-subcard p-3 mb-3">
    <div class="d-flex justify-content-between align-items-center flex-wrap gap-2 mb-3">
      <span class="small text-secondary fw-semibold">Visible on Stage &amp; Player Screens</span>
      <span class="small text-secondary d-inline-flex align-items-center gap-3">
        <span class="d-inline-flex align-items-center gap-1">
          <span class="ms-host-hint-swatch ms-host-hint-swatch--revealed"></span>
          <span>Shown</span>
        </span>
        <span class="d-inline-flex align-items-center gap-1">
          <span class="ms-host-hint-swatch ms-host-hint-swatch--hidden"></span>
          <span>Hidden</span>
        </span>
      </span>
    </div>

    <div class="d-flex flex-column gap-3">
      <div v-for="row in rows" :key="row.key">
        <div class="d-flex justify-content-between align-items-center mb-1">
          <span class="small text-secondary">{{ row.label }}</span>
          <span
            v-if="row.data.totalLetters > 0"
            class="small text-secondary font-monospace"
          >
            {{ row.data.revealedLetters }}/{{ row.data.totalLetters }}
          </span>
        </div>
        <div
          v-if="row.data.words.length > 0"
          class="ms-host-hint-words"
          role="region"
          :aria-label="row.ariaLabel"
        >
          <div
            v-for="(word, wordIdx) in row.data.words"
            :key="`${row.key}-${wordIdx}-${word.length}`"
            class="ms-host-hint-word"
          >
            <span
              v-for="(slot, slotIdx) in word"
              :key="`${row.key}-${wordIdx}-${slotIdx}`"
              class="ms-host-hint-tile"
              :class="`ms-host-hint-tile--${slot.state}`"
            >
              {{ slot.char }}
            </span>
          </div>
        </div>
        <div v-else class="small text-secondary">Preparing reveal board...</div>
      </div>
    </div>
  </div>
</template>
