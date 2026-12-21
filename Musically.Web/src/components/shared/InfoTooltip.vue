<script setup lang="ts">
defineProps<{
  text: string;
  label?: string;
}>();
</script>

<template>
  <span
    class="ms-info-tip d-inline-flex align-items-center ms-1"
    tabindex="0"
    role="note"
    :aria-label="label ? `${label}: ${text}` : text"
    :title="text"
  >
    <i class="bi bi-info-circle" aria-hidden="true"></i>
    <span class="ms-info-tip__bubble" aria-hidden="true">{{ text }}</span>
  </span>
</template>

<style scoped>
.ms-info-tip {
  position: relative;
  color: rgba(226, 232, 240, 0.88);
  cursor: help;
  font-size: 0.9em;
  line-height: 1;
  vertical-align: middle;
  outline: none;
  transition: color 0.12s ease;
}

.ms-info-tip:hover,
.ms-info-tip:focus-visible {
  color: var(--bs-warning, #ffc107);
}

.ms-info-tip__bubble {
  position: absolute;
  bottom: calc(100% + 6px);
  left: 50%;
  transform: translateX(-50%);
  width: max-content;
  max-width: 16rem;
  padding: 0.4rem 0.6rem;
  border-radius: 0.45rem;
  background: rgba(15, 23, 42, 0.96);
  border: 1px solid rgba(255, 255, 255, 0.16);
  color: #f8fafc;
  font-size: 0.72rem;
  font-weight: 400;
  line-height: 1.35;
  text-align: left;
  white-space: normal;
  box-shadow: 0 8px 24px rgba(0, 0, 0, 0.45);
  pointer-events: none;
  opacity: 0;
  visibility: hidden;
  transition: opacity 0.12s ease;
  z-index: 1050;
}

.ms-info-tip:hover .ms-info-tip__bubble,
.ms-info-tip:focus .ms-info-tip__bubble,
.ms-info-tip:focus-visible .ms-info-tip__bubble {
  opacity: 1;
  visibility: visible;
}
</style>
