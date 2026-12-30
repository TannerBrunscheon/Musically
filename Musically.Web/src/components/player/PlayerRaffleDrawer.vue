<script setup lang="ts">
import { Ticket, X } from '@lucide/vue';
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
  <div v-if="tickets.length > 0 || myPendingWinningTicket || toastMessage" class="flex flex-col gap-2">
    <!-- Award Toast -->
    <div
      v-if="toastMessage"
      class="ms-alert ms-alert-warning py-2 px-3 text-xs font-semibold flex justify-between items-center mb-0 gap-2"
      data-testid="player-raffle-toast"
    >
      <span class="inline-flex items-center gap-1.5">
        <Ticket :size="15" aria-hidden="true" />
        <span>{{ toastMessage }}</span>
      </span>
      <button
        type="button"
        class="bg-transparent border-0 p-0 text-ink cursor-pointer"
        aria-label="Dismiss notification"
        @click="emit('dismiss-toast')"
      >
        <X :size="14" aria-hidden="true" />
      </button>
    </div>

    <!-- Winner Claim Banner / Bartender Pass -->
    <div
      v-if="myPendingWinningTicket"
      class="ms-card p-3 text-center"
      :class="
        activeDraw?.status === RaffleDrawStatus.Claimed
          ? 'border-success bg-success/15 text-emerald-100'
          : 'border-accent'
      "
      data-testid="player-raffle-claim-banner"
    >
      <template v-if="activeDraw?.status === RaffleDrawStatus.Claimed">
        <div class="text-xs uppercase font-bold mb-1">Claimed &mdash; Show Host / Bartender</div>
        <div class="text-4xl font-bold font-mono">
          {{ formatTicket(myPendingWinningTicket.ticketNumber) }}
        </div>
      </template>
      <template v-else>
        <div class="text-xs uppercase text-accent font-bold mb-2">
          You Won a Drink Raffle!
        </div>
        <button
          type="button"
          class="ms-btn ms-btn-accent w-full"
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
        class="ms-btn ms-btn-sm ms-btn-ghost font-mono ms-raffle-summary"
        data-testid="player-raffle-pill"
      >
        <Ticket :size="14" class="text-accent" aria-hidden="true" />
        <span>{{ activeTicketCount }} Ticket{{ activeTicketCount === 1 ? '' : 's' }}</span>
      </summary>

      <div
        class="ms-subcard p-3 flex flex-col gap-2 mt-2"
        data-testid="player-raffle-drawer"
      >
        <div class="text-xs uppercase text-ink-muted font-semibold">Your Raffle Tickets</div>
        <div
          v-for="ticket in tickets"
          :key="ticket.ticketNumber"
          class="flex justify-between items-center text-xs py-1.5 border-t border-white/10"
        >
          <div>
            <span class="font-mono text-accent font-bold mr-2">
              {{ formatTicket(ticket.ticketNumber) }}
            </span>
            <span class="text-ink">{{ ticket.reasonLabel }}</span>
          </div>
          <span class="text-ink-muted">{{ statusLabel(ticket.status) }}</span>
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
