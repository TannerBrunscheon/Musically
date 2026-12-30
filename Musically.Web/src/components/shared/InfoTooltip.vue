<script setup lang="ts">
import { Info } from '@lucide/vue';
import { computed, useId, useTemplateRef } from 'vue';

const { text, label } = defineProps<{
  text: string;
  label?: string;
}>();

const tipId = useId();
const bubbleRef = useTemplateRef<HTMLElement>('bubbleRef');
const anchorName = computed(() => `--ms-tip-${tipId.replace(/[^a-zA-Z0-9_-]/g, '')}`);

function showTip(): void {
  const el = bubbleRef.value;
  if (!el || typeof el.showPopover !== 'function') {
    return;
  }
  try {
    if (!el.matches(':popover-open')) {
      el.showPopover();
    }
  } catch {
    // Ignore unsupported popover state errors.
  }
}

function hideTip(): void {
  const el = bubbleRef.value;
  if (!el || typeof el.hidePopover !== 'function') {
    return;
  }
  try {
    if (el.matches(':popover-open')) {
      el.hidePopover();
    }
  } catch {
    // Ignore unsupported popover state errors.
  }
}

function handlePointerEnter(event: PointerEvent): void {
  if (event.pointerType !== 'touch') {
    showTip();
  }
}

function handlePointerLeave(event: PointerEvent): void {
  if (event.pointerType !== 'touch') {
    hideTip();
  }
}
</script>

<template>
  <span class="ms-info-tip-wrap inline-flex items-center shrink-0 ml-1">
    <button
      type="button"
      class="ms-info-tip"
      :popovertarget="tipId"
      :aria-label="label ? `Info about ${label}` : 'More information'"
      :style="{ anchorName }"
      @pointerenter="handlePointerEnter"
      @pointerleave="handlePointerLeave"
      @focus="showTip"
      @blur="hideTip"
      @click.stop
    >
      <Info :size="13" aria-hidden="true" />
    </button>
    <span
      :id="tipId"
      ref="bubbleRef"
      popover="auto"
      role="tooltip"
      class="ms-info-tip__bubble"
      :style="{ positionAnchor: anchorName }"
    >
      {{ text }}
    </span>
  </span>
</template>

<style scoped>
.ms-info-tip-wrap {
  vertical-align: middle;
}

.ms-info-tip {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  padding: 0.1rem;
  border: 0;
  border-radius: 999px;
  background: transparent;
  color: rgba(226, 232, 240, 0.88);
  cursor: help;
  font-size: 0.9em;
  line-height: 1;
}

@media (prefers-reduced-motion: no-preference) {
  .ms-info-tip {
    transition: color 0.12s ease;
  }
}

.ms-info-tip:hover,
.ms-info-tip:focus-visible {
  color: var(--color-accent-text, #ff5c8d);
}

.ms-info-tip__bubble {
  position: fixed;
  inset: auto;
  top: 50%;
  left: 50%;
  transform: translate(-50%, -50%);
  width: max-content;
  max-width: min(18rem, calc(100vw - 2rem));
  margin: 0;
  padding: 0.5rem 0.7rem;
  border-radius: 0.45rem;
  background: rgba(23, 21, 31, 0.98);
  border: 1px solid rgba(255, 255, 255, 0.2);
  color: #f8fafc;
  font-size: 0.78rem;
  font-weight: 400;
  line-height: 1.4;
  text-align: left;
  white-space: normal;
  box-shadow: 0 8px 24px rgba(0, 0, 0, 0.5);
}

.ms-info-tip__bubble:not(:popover-open) {
  display: none;
}

@supports (position-area: top) {
  .ms-info-tip__bubble {
    top: auto;
    left: auto;
    transform: none;
    position-area: top center;
    margin-bottom: 0.4rem;
    position-try-fallbacks: flip-block, flip-inline;
  }
}
</style>
