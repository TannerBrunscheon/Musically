<script setup lang="ts">
import { Ticket } from '@lucide/vue';
import { computed, onBeforeUnmount, onScopeDispose, shallowRef, useTemplateRef, watch } from 'vue';
import { RaffleDrawStatus, type RaffleDrawPublicDto } from '@/types/game';

const { draw } = defineProps<{
  draw: RaffleDrawPublicDto | null;
}>();

const rollingNumber = shallowRef(1);
const dialogRef = useTemplateRef<HTMLDialogElement>('dialogRef');
let spinInterval: ReturnType<typeof setInterval> | null = null;

function stopSpinVisual(): void {
  if (spinInterval !== null) {
    clearInterval(spinInterval);
    spinInterval = null;
  }
}

watch(
  () => draw?.status,
  (status) => {
    stopSpinVisual();
    if (status === RaffleDrawStatus.Spinning) {
      spinInterval = setInterval(() => {
        const max = Math.max(10, draw?.eligibleTicketCount ?? 25);
        rollingNumber.value = ((rollingNumber.value * 7 + 3) % max) + 1;
      }, 90);
    }
  },
  { immediate: true },
);

onScopeDispose(stopSpinVisual);

const isVisible = computed(
  () =>
    draw !== null &&
    (draw.status === RaffleDrawStatus.Spinning ||
      draw.status === RaffleDrawStatus.PendingClaim ||
      draw.status === RaffleDrawStatus.Claimed),
);

watch(
  [isVisible, dialogRef],
  ([visible, el]) => {
    if (!el) return;
    if (visible && !el.open && typeof el.showModal === 'function') {
      el.showModal();
    } else if (!visible && el.open && typeof el.close === 'function') {
      el.close();
    }
  },
  { immediate: true, flush: 'post' },
);

onBeforeUnmount(() => {
  const el = dialogRef.value;
  if (el?.open && typeof el.close === 'function') {
    el.close();
  }
});

const formattedNumber = computed(() => {
  const num =
    draw?.status === RaffleDrawStatus.Spinning
      ? rollingNumber.value
      : (draw?.winningTicketNumber ?? 0);
  return `#${String(num).padStart(3, '0')}`;
});
</script>

<template>
  <dialog
    v-if="isVisible && draw"
    ref="dialogRef"
    class="ms-raffle-overlay"
    aria-label="Drink Raffle Draw"
    data-testid="stage-raffle-draw-overlay"
    @cancel.prevent
  >
    <div class="ms-raffle-center">
      <div class="ms-card border-accent p-8 text-center shadow-2xl max-w-lg w-full">
        <div class="text-xs uppercase text-accent font-semibold mb-2 inline-flex items-center justify-center gap-1.5">
          <Ticket :size="15" aria-hidden="true" />
          <span>Drink Raffle Draw</span>
        </div>

        <div
          class="text-6xl sm:text-7xl font-bold font-mono mb-3"
          :class="draw.status === RaffleDrawStatus.Spinning ? 'text-info' : 'text-accent'"
        >
          {{ formattedNumber }}
        </div>

        <template v-if="draw.status === RaffleDrawStatus.Spinning">
          <div class="text-2xl text-ink mb-1">Drawing Winner&hellip;</div>
          <div class="text-xs text-ink-muted">
            {{ draw.eligibleTicketCount }} eligible tickets across {{ draw.eligiblePlayerCount }} players
          </div>
        </template>
        <template v-else>
          <div class="text-3xl sm:text-4xl font-bold text-ink mb-1">{{ draw.winnerDisplayName }}</div>
          <div class="text-ink-muted mb-3">{{ draw.winnerReasonLabel }}</div>
          <div
            class="text-lg font-bold uppercase"
            :class="draw.status === RaffleDrawStatus.Claimed ? 'text-success' : 'text-accent'"
          >
            {{
              draw.status === RaffleDrawStatus.Claimed
                ? 'Claimed — Grab Your Drink!'
                : 'Check Your Phone to Claim!'
            }}
          </div>
        </template>
      </div>
    </div>
  </dialog>
</template>

<style scoped>
.ms-raffle-overlay {
  margin: 0;
  padding: 1.5rem;
  border: 0;
  width: 100%;
  height: 100%;
  max-width: 100%;
  max-height: 100%;
  background: transparent;
}

.ms-raffle-overlay::backdrop {
  background: rgba(8, 11, 20, 0.88);
  backdrop-filter: blur(8px);
}

.ms-raffle-center {
  display: flex;
  align-items: center;
  justify-content: center;
  width: 100%;
  height: 100%;
}
</style>
