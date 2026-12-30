<script setup lang="ts">
import { ExternalLink, Monitor } from '@lucide/vue';
import { computed } from 'vue';
import InfoTooltip from '@/components/shared/InfoTooltip.vue';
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
  <section class="ms-card px-3.5 py-2.5">
    <div class="flex flex-wrap items-center justify-between gap-2.5">
      <div class="inline-flex items-center gap-2">
        <Monitor :size="16" class="text-accent shrink-0" aria-hidden="true" />
        <span class="text-sm font-bold text-ink">Stage Display</span>
        <InfoTooltip
          label="Stage Display"
          text="Silent read-only TV screen · audio plays strictly from this Host Console."
        />
      </div>

      <div class="flex flex-wrap items-center justify-end gap-2">
        <button
          type="button"
          class="ms-btn ms-btn-sm ms-btn-ghost"
          :disabled="resolvedBusyAction || !resolvedStageUrl"
          @click="handleCopyStageLink"
        >
          {{ resolvedCopiedStageLink ? 'Stage Link Copied' : 'Copy Stage Link' }}
        </button>
        <button
          type="button"
          class="ms-btn ms-btn-sm ms-btn-ghost"
          :disabled="resolvedBusyAction"
          title="Rotate display token and immediately disconnect prior Stage screens"
          @click="handleRegenerateStageLink"
        >
          Regenerate Display Link
        </button>
        <button
          type="button"
          class="ms-btn ms-btn-sm ms-btn-accent"
          :disabled="resolvedBusyAction"
          @click="handleOpenStage"
        >
          <span>Open Stage Display</span>
          <ExternalLink :size="14" aria-hidden="true" />
        </button>
      </div>
    </div>
  </section>
</template>
