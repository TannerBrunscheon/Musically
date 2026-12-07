<script setup lang="ts">
defineProps<{
  stageUrl: string;
  copiedStageLink: boolean;
  busyAction: boolean;
}>();

const emit = defineEmits<{
  'open-stage': [];
  'copy-stage-link': [];
  'regenerate-stage-link': [];
}>();
</script>

<template>
  <section class="ms-card p-3">
    <div class="d-flex flex-wrap align-items-center justify-content-between gap-2">
      <div class="d-flex flex-wrap align-items-center gap-2">
        <span class="small text-secondary fw-semibold me-1">Stage Display</span>
        <button
          type="button"
          class="btn btn-sm btn-warning fw-semibold text-dark"
          :disabled="busyAction"
          @click="emit('open-stage')"
        >
          Open Stage Display
        </button>
        <button
          type="button"
          class="btn btn-sm ms-btn-ghost"
          :disabled="busyAction || !stageUrl"
          @click="emit('copy-stage-link')"
        >
          {{ copiedStageLink ? 'Stage Link Copied' : 'Copy Stage Link' }}
        </button>
        <button
          type="button"
          class="btn btn-sm ms-btn-ghost"
          :disabled="busyAction"
          title="Rotate display token and immediately disconnect prior Stage screens"
          @click="emit('regenerate-stage-link')"
        >
          Regenerate Display Link
        </button>
      </div>
      <div class="small text-secondary">
        Silent read-only TV screen &middot; audio plays strictly from this Host Console.
      </div>
    </div>
  </section>
</template>
