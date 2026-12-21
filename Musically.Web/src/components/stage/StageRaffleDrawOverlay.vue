<script setup lang="ts">
import { computed, onScopeDispose, ref, watch } from 'vue';
import { RaffleDrawStatus, type RaffleDrawPublicDto } from '@/types/game';

const { draw } = defineProps<{
  draw: RaffleDrawPublicDto | null;
}>();

const rollingNumber = ref(1);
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

const formattedNumber = computed(() => {
  const num =
    draw?.status === RaffleDrawStatus.Spinning
      ? rollingNumber.value
      : (draw?.winningTicketNumber ?? 0);
  return `#${String(num).padStart(3, '0')}`;
});
</script>

<template>
  <div
    v-if="isVisible && draw"
    class="ms-raffle-overlay d-flex align-items-center justify-content-center p-4"
    role="dialog"
    aria-label="Drink Raffle Draw"
    data-testid="stage-raffle-draw-overlay"
  >
    <div class="ms-card border-warning p-5 text-center shadow-lg" style="max-width: 34rem; width: 100%">
      <div class="small text-uppercase text-warning fw-semibold mb-2">
        <i class="bi bi-ticket-perforated me-2"></i>Drink Raffle Draw
      </div>

      <div
        class="display-1 fw-bold font-monospace mb-3"
        :class="draw.status === RaffleDrawStatus.Spinning ? 'text-info' : 'text-warning'"
      >
        {{ formattedNumber }}
      </div>

      <template v-if="draw.status === RaffleDrawStatus.Spinning">
        <div class="fs-4 text-light mb-1">Drawing Winner&hellip;</div>
        <div class="small text-secondary">
          {{ draw.eligibleTicketCount }} eligible tickets across {{ draw.eligiblePlayerCount }} players
        </div>
      </template>
      <template v-else>
        <div class="display-6 fw-bold text-light mb-1">{{ draw.winnerDisplayName }}</div>
        <div class="text-secondary mb-3">{{ draw.winnerReasonLabel }}</div>
        <div
          class="fs-5 fw-bold text-uppercase"
          :class="draw.status === RaffleDrawStatus.Claimed ? 'text-success' : 'text-warning'"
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
</template>

<style scoped>
.ms-raffle-overlay {
  position: fixed;
  inset: 0;
  z-index: 1040;
  background: rgba(8, 11, 20, 0.88);
  backdrop-filter: blur(8px);
}
</style>
