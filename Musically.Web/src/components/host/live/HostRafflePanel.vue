<script setup lang="ts">
import { computed, onMounted, onScopeDispose, shallowRef } from 'vue';
import { useOptionalHostSession } from '@/composables/host/hostSessionContext';
import {
  RaffleDrawStatus,
  type RaffleHostLedgerDto,
  RaffleTicketStatus,
  RoomStatus,
} from '@/types/game';

const session = useOptionalHostSession();
const ledger = shallowRef<RaffleHostLedgerDto | null>(null);
const busy = shallowRef(false);
const errorMessage = shallowRef<string | null>(null);
let unsubLedger: (() => void) | null = null;
let unsubDraw: (() => void) | null = null;

const rafflesEnabled = computed(() => Boolean(session?.options.roomOptions.value.raffles?.enabled));
const canDrawNow = computed(() => {
  if (!session) return false;
  const status = session.live.status.value;
  return (
    status === RoomStatus.SongSummary ||
    status === RoomStatus.RoundSummary ||
    status === RoomStatus.Finished
  );
});

const activeDraw = computed(() => ledger.value?.activeDraw ?? null);
const isDrawActive = computed(
  () =>
    activeDraw.value !== null &&
    (activeDraw.value.status === RaffleDrawStatus.Spinning ||
      activeDraw.value.status === RaffleDrawStatus.PendingClaim ||
      activeDraw.value.status === RaffleDrawStatus.Claimed),
);

function formatTicket(num?: number | null): string {
  return num ? `#${String(num).padStart(3, '0')}` : '#---';
}

function ticketStatusLabel(status: RaffleTicketStatus): string {
  switch (status) {
    case RaffleTicketStatus.WonPendingClaim:
      return 'Pending Claim';
    case RaffleTicketStatus.Claimed:
      return 'Claimed';
    case RaffleTicketStatus.HandedOut:
      return 'Handed Out';
    case RaffleTicketStatus.Voided:
      return 'Voided';
    default:
      return 'Active';
  }
}

async function refreshLedger(): Promise<void> {
  if (!session?.roomCode.value) return;
  try {
    ledger.value = await session.hub.host.getHostRaffleState(
      session.roomCode.value,
      session.requireHostToken(),
    );
  } catch (err) {
    errorMessage.value = err instanceof Error ? err.message : 'Unable to load raffle state.';
  }
}

async function drawTicket(): Promise<void> {
  if (!session?.roomCode.value) return;
  busy.value = true;
  errorMessage.value = null;
  try {
    await session.hub.host.drawRaffleTicket(session.roomCode.value, session.requireHostToken());
  } catch (err) {
    errorMessage.value = err instanceof Error ? err.message : 'Failed to draw ticket.';
  } finally {
    busy.value = false;
  }
}

async function markHandedOut(): Promise<void> {
  if (!session?.roomCode.value) return;
  busy.value = true;
  errorMessage.value = null;
  try {
    await session.hub.host.markRaffleTokenHandedOut(
      session.roomCode.value,
      session.requireHostToken(),
    );
  } catch (err) {
    errorMessage.value = err instanceof Error ? err.message : 'Failed to mark token handed out.';
  } finally {
    busy.value = false;
  }
}

async function voidDraw(): Promise<void> {
  if (!session?.roomCode.value) return;
  busy.value = true;
  errorMessage.value = null;
  try {
    await session.hub.host.voidRaffleDraw(session.roomCode.value, session.requireHostToken());
  } catch (err) {
    errorMessage.value = err instanceof Error ? err.message : 'Failed to void draw.';
  } finally {
    busy.value = false;
  }
}

onMounted(() => {
  if (!session) return;
  unsubLedger = session.hub.setHandlers({
    RaffleHostLedgerUpdated: (next) => {
      ledger.value = next;
    },
  });
  unsubDraw = session.hub.setHandlers({
    RaffleDrawUpdated: (draw) => {
      if (ledger.value) {
        ledger.value = { ...ledger.value, activeDraw: draw };
      }
    },
  });
  if (rafflesEnabled.value) {
    void refreshLedger();
  }
});

onScopeDispose(() => {
  unsubLedger?.();
  unsubDraw?.();
});
</script>

<template>
  <section
    v-if="rafflesEnabled && canDrawNow"
    class="ms-card p-4 d-flex flex-column gap-3"
    data-testid="host-raffle-panel"
  >
    <div class="d-flex justify-content-between align-items-center gap-2 flex-wrap">
      <div>
        <div class="small text-uppercase text-warning fw-semibold">
          <i class="bi bi-ticket-perforated me-1"></i>Drink Raffle
        </div>
        <div class="small text-secondary">
          {{ ledger?.eligibleTicketCount ?? 0 }} eligible ticket{{
            (ledger?.eligibleTicketCount ?? 0) === 1 ? '' : 's'
          }}
          ({{ ledger?.eligiblePlayerCount ?? 0 }} connected player{{
            (ledger?.eligiblePlayerCount ?? 0) === 1 ? '' : 's'
          }})
        </div>
      </div>

      <div class="d-flex flex-wrap gap-2">
        <button
          v-if="!isDrawActive"
          type="button"
          class="btn btn-sm btn-warning fw-bold text-dark"
          :disabled="busy || (ledger?.eligibleTicketCount ?? 0) === 0"
          data-testid="draw-raffle-ticket-btn"
          @click="drawTicket"
        >
          <i class="bi bi-shuffle me-1"></i>Draw Drink Ticket
        </button>
        <template v-else>
          <button
            v-if="
              activeDraw?.status === RaffleDrawStatus.PendingClaim ||
              activeDraw?.status === RaffleDrawStatus.Claimed
            "
            type="button"
            class="btn btn-sm btn-success fw-bold"
            :disabled="busy"
            data-testid="mark-raffle-handed-out-btn"
            @click="markHandedOut"
          >
            <i class="bi bi-check2-circle me-1"></i>Mark Token Handed Out
          </button>
          <button
            type="button"
            class="btn btn-sm btn-outline-danger fw-semibold"
            :disabled="busy"
            data-testid="void-raffle-draw-btn"
            @click="voidDraw"
          >
            Redraw / Void Unclaimed
          </button>
        </template>
      </div>
    </div>

    <div v-if="errorMessage" class="alert alert-danger py-2 small mb-0">{{ errorMessage }}</div>

    <div v-if="activeDraw && isDrawActive" class="ms-subcard p-3">
      <div v-if="activeDraw.status === RaffleDrawStatus.Spinning" class="small text-info fw-semibold">
        Spinning on Stage Display&hellip; Auto-Advance paused.
      </div>
      <div v-else class="d-flex justify-content-between align-items-center flex-wrap gap-2">
        <div>
          <span class="font-monospace text-warning fw-bold me-2">
            {{ formatTicket(activeDraw.winningTicketNumber) }}
          </span>
          <strong class="text-light">{{ activeDraw.winnerDisplayName }}</strong>
          <span class="small text-secondary ms-2">{{ activeDraw.winnerReasonLabel }}</span>
        </div>
        <span
          class="small text-uppercase fw-semibold"
          :class="
            activeDraw.status === RaffleDrawStatus.Claimed ? 'text-success' : 'text-warning'
          "
        >
          {{ activeDraw.status === RaffleDrawStatus.Claimed ? 'Claimed' : 'Pending Claim' }}
        </span>
      </div>
    </div>

    <div
      v-if="ledger && ledger.tickets.length > 0"
      class="table-responsive"
      style="max-height: 11rem; overflow-y: auto"
    >
      <table class="table table-dark table-sm align-middle mb-0 small">
        <thead>
          <tr class="text-secondary">
            <th>Ticket</th>
            <th>Player</th>
            <th>Reason</th>
            <th class="text-end">Status</th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="ticket in ledger.tickets.slice(0, 25)" :key="ticket.ticketNumber">
            <td class="font-monospace text-warning">{{ formatTicket(ticket.ticketNumber) }}</td>
            <td>{{ ticket.displayName }}</td>
            <td class="text-secondary">{{ ticket.reasonLabel }}</td>
            <td class="text-end text-secondary">{{ ticketStatusLabel(ticket.status) }}</td>
          </tr>
        </tbody>
      </table>
    </div>
  </section>
</template>
