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
    <div class="flex justify-between items-center flex-wrap gap-2 mb-3">
      <span class="text-xs text-ink-muted font-semibold">Visible on Stage &amp; Player Screens</span>
      <span class="text-xs text-ink-muted inline-flex items-center gap-3">
        <span class="inline-flex items-center gap-1">
          <span class="ms-host-hint-swatch ms-host-hint-swatch--revealed"></span>
          <span>Shown</span>
        </span>
        <span class="inline-flex items-center gap-1">
          <span class="ms-host-hint-swatch ms-host-hint-swatch--hidden"></span>
          <span>Hidden</span>
        </span>
      </span>
    </div>

    <div class="flex flex-col gap-3">
      <div v-for="row in rows" :key="row.key">
        <div class="flex justify-between items-center mb-1">
          <span class="text-xs text-ink-muted">{{ row.label }}</span>
          <span
            v-if="row.data.totalLetters > 0"
            class="text-xs text-ink-muted font-mono"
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
        <div v-else class="text-xs text-ink-muted">Preparing reveal board...</div>
      </div>
    </div>
  </div>
</template>

<style scoped>
/* Host-perspective live reveal preview (lit = visible to players, dim = ghosted hidden letter) */
.ms-host-hint-words {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 0.35rem 0.7rem;
}

.ms-host-hint-word {
  display: inline-flex;
  flex-wrap: nowrap;
  align-items: center;
  gap: 0.16rem;
}

.ms-host-hint-tile {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 1.45rem;
  height: 1.75rem;
  border-radius: 0.3rem;
  font-family: var(--font-mono);
  font-size: 0.85rem;
  font-weight: 800;
  text-transform: uppercase;
  line-height: 1;
  user-select: none;
}

@media (prefers-reduced-motion: no-preference) {
  .ms-host-hint-tile {
    transition:
      background-color 160ms ease,
      border-color 160ms ease,
      color 160ms ease;
  }
}

.ms-host-hint-tile--revealed {
  background-color: #ffffff;
  border: 1px solid #ffffff;
  color: var(--color-canvas);
  box-shadow: 0 2px 0 var(--color-accent);
}

.ms-host-hint-tile--hidden {
  background-color: rgb(255 255 255 / 0.03);
  border: 1px dashed rgb(196 184 192 / 0.28);
  color: rgb(196 184 192 / 0.45);
  font-weight: 500;
}

.ms-host-hint-tile--punct {
  width: auto;
  min-width: 0.55rem;
  padding: 0 0.05rem;
  background-color: transparent;
  border-color: transparent;
  box-shadow: none;
  color: var(--color-accent-text);
}

.ms-host-hint-swatch {
  display: inline-block;
  width: 0.625rem;
  height: 0.625rem;
  border-radius: 0.15rem;
  vertical-align: -1px;
}

.ms-host-hint-swatch--revealed {
  background-color: #ffffff;
  border: 1px solid var(--color-accent);
}

.ms-host-hint-swatch--hidden {
  background-color: rgb(255 255 255 / 0.04);
  border: 1px dashed rgb(196 184 192 / 0.45);
}
</style>
