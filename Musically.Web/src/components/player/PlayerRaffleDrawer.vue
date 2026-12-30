<script setup lang="ts">
import { computed } from 'vue';
import {
  RaffleDrawStatus,
  type RaffleDrawPublicDto,
  type RaffleTicketDto,
  RaffleTicketStatus,
} from '@/types/game';

const {
  tickets,
  activeDraw,
  toastMessage = null,
  claiming = false,
} = defineProps<{
  tickets: RaffleTicketDto[];
  activeDraw: RaffleDrawPublicDto | null;
  toastMessage?: string | null;
  claiming?: boolean;
}>();

const emit = defineEmits<{
  'claim-ticket': [ticketNumber: number];
  'dismiss-toast': [];
}>();

const activeTicketCount = computed(
  () => tickets.filter((t) => t.status === RaffleTicketStatus.Active).length,
);

const myPendingWinningTicket = computed(() => {
  if (!activeDraw?.winningTicketNumber) return null;
  if (
    activeDraw.status !== RaffleDrawStatus.PendingClaim &&
    activeDraw.status !== RaffleDrawStatus.Claimed
  ) {
    return null;
  }
  return tickets.find((t) => t.ticketNumber === activeDraw.winningTicketNumber) ?? null;
});

function formatTicket(num: number): string {
  return `#${String(num).padStart(3, '0')}`;
}

function statusLabel(status: RaffleTicketStatus): string {
  switch (status) {
    case RaffleTicketStatus.WonPendingClaim:
      return 'WINNER — Claim!';
    case RaffleTicketStatus.Claimed:
      return 'Claimed';
    case RaffleTicketStatus.HandedOut:
      return 'Redeemed';
    case RaffleTicketStatus.Voided:
      return 'Voided';
    default:
      return 'Active';
  }
}
</script>

<template>
  <div v-if="tickets.length > 0 || myPendingWinningTicket || toastMessage" class="d-flex flex-column gap-2">
    <!-- Award Toast -->
    <div
      v-if="toastMessage"
      class="alert alert-warning py-2 px-3 small fw-semibold d-flex justify-content-between align-items-center mb-0"
      data-testid="player-raffle-toast"
    >
      <span><i class="bi bi-ticket-perforated-fill me-2" aria-hidden="true"></i>{{ toastMessage }}</span>
      <button
        type="button"
        class="btn-close btn-sm"
        aria-label="Dismiss notification"
        @click="emit('dismiss-toast')"
      ></button>
    </div>

    <!-- Winner Claim Banner / Bartender Pass -->
    <div
      v-if="myPendingWinningTicket"
      class="ms-card p-3 text-center"
      :class="
        activeDraw?.status === RaffleDrawStatus.Claimed
          ? 'border-success bg-success-subtle text-success-emphasis'
          : 'border-warning'
      "
      data-testid="player-raffle-claim-banner"
    >
      <template v-if="activeDraw?.status === RaffleDrawStatus.Claimed">
        <div class="small text-uppercase fw-bold mb-1">Claimed &mdash; Show Host / Bartender</div>
        <div class="display-6 fw-bold font-monospace">
          {{ formatTicket(myPendingWinningTicket.ticketNumber) }}
        </div>
      </template>
      <template v-else>
        <div class="small text-uppercase text-warning fw-bold mb-2">
          You Won a Drink Raffle!
        </div>
        <button
          type="button"
          class="btn btn-warning fw-bold text-dark w-100"
          :disabled="claiming"
          data-testid="player-claim-drink-btn"
          @click="emit('claim-ticket', myPendingWinningTicket.ticketNumber)"
        >
          Tap to Claim Drink ({{ formatTicket(myPendingWinningTicket.ticketNumber) }})
        </button>
      </template>
    </div>

    <!-- Persistent Ticket Pill & Native Collapsible Drawer -->
    <details class="ms-raffle-details">
      <summary
        class="btn btn-sm ms-btn-ghost font-monospace ms-raffle-summary"
        data-testid="player-raffle-pill"
      >
        <i class="bi bi-ticket-perforated text-warning me-1" aria-hidden="true"></i>
        {{ activeTicketCount }} Ticket{{ activeTicketCount === 1 ? '' : 's' }}
      </summary>

      <div
        class="ms-subcard p-3 d-flex flex-column gap-2 mt-2"
        data-testid="player-raffle-drawer"
      >
        <div class="small text-uppercase text-secondary fw-semibold">Your Raffle Tickets</div>
        <div
          v-for="ticket in tickets"
          :key="ticket.ticketNumber"
          class="d-flex justify-content-between align-items-center small py-1 border-top border-secondary-subtle"
        >
          <div>
            <span class="font-monospace text-warning fw-bold me-2">
              {{ formatTicket(ticket.ticketNumber) }}
            </span>
            <span class="text-light">{{ ticket.reasonLabel }}</span>
          </div>
          <span class="text-secondary">{{ statusLabel(ticket.status) }}</span>
        </div>
      </div>
    </details>
  </div>
</template>

<style scoped>
.ms-raffle-details {
  display: flex;
  flex-direction: column;
}

.ms-raffle-summary {
  align-self: flex-end;
  list-style: none;
}

.ms-raffle-summary::-webkit-details-marker {
  display: none;
}
</style>
