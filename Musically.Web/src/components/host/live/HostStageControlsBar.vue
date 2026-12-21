<script setup lang="ts">
import { computed } from 'vue';
import { useOptionalHostSession } from '@/composables/host/hostSessionContext';

const props = defineProps<{
  stageUrl?: string;
  copiedStageLink?: boolean;
  busyAction?: boolean;
}>();

const emit = defineEmits<{
  'open-stage': [];
  'copy-stage-link': [];
  'regenerate-stage-link': [];
}>();

const session = useOptionalHostSession();

const resolvedStageUrl = computed(() =>
  session ? session.stage.stageUrl.value : (props.stageUrl ?? ''),
);
const resolvedCopiedStageLink = computed(() =>
  session ? session.stage.copiedStageLink.value : Boolean(props.copiedStageLink),
);
const resolvedBusyAction = computed(() =>
  session ? session.ui.busyAction.value : Boolean(props.busyAction),
);

function handleOpenStage(): void {
  if (session) {
    void session.stage.openStageDisplay();
    return;
  }
  emit('open-stage');
}

function handleCopyStageLink(): void {
  if (session) {
    void session.stage.copyStageLink();
    return;
  }
  emit('copy-stage-link');
}

function handleRegenerateStageLink(): void {
  if (session) {
    void session.stage.regenerateDisplayLink();
    return;
  }
  emit('regenerate-stage-link');
}
</script>

<template>
  <section class="ms-card p-3">
    <div class="d-flex flex-wrap align-items-center justify-content-between gap-2">
      <div class="d-flex flex-wrap align-items-center gap-2">
        <span class="small text-secondary fw-semibold me-1">Stage Display</span>
        <button
          type="button"
          class="btn btn-sm btn-warning fw-semibold text-dark"
          :disabled="resolvedBusyAction"
          @click="handleOpenStage"
        >
          Open Stage Display
        </button>
        <button
          type="button"
          class="btn btn-sm ms-btn-ghost"
          :disabled="resolvedBusyAction || !resolvedStageUrl"
          @click="handleCopyStageLink"
        >
          {{ resolvedCopiedStageLink ? 'Stage Link Copied' : 'Copy Stage Link' }}
        </button>
        <button
          type="button"
          class="btn btn-sm ms-btn-ghost"
          :disabled="resolvedBusyAction"
          title="Rotate display token and immediately disconnect prior Stage screens"
          @click="handleRegenerateStageLink"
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
