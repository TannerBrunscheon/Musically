<script setup lang="ts">
import { CheckCircle2, Shuffle, Ticket } from '@lucide/vue';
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
    class="ms-card p-4 flex flex-col gap-3"
    data-testid="host-raffle-panel"
  >
    <div class="flex justify-between items-center gap-2 flex-wrap">
      <div>
        <div class="text-xs uppercase text-accent font-semibold inline-flex items-center gap-1">
          <Ticket :size="14" aria-hidden="true" />
          <span>Drink Raffle</span>
        </div>
        <div class="text-xs text-ink-muted">
          {{ ledger?.eligibleTicketCount ?? 0 }} eligible ticket{{
            (ledger?.eligibleTicketCount ?? 0) === 1 ? '' : 's'
          }}
          ({{ ledger?.eligiblePlayerCount ?? 0 }} connected player{{
            (ledger?.eligiblePlayerCount ?? 0) === 1 ? '' : 's'
          }})
        </div>
      </div>

      <div class="flex flex-wrap gap-2">
        <button
          v-if="!isDrawActive"
          type="button"
          class="ms-btn ms-btn-sm ms-btn-accent"
          :disabled="busy || (ledger?.eligibleTicketCount ?? 0) === 0"
          data-testid="draw-raffle-ticket-btn"
          @click="drawTicket"
        >
          <Shuffle :size="14" aria-hidden="true" />
          <span>Draw Drink Ticket</span>
        </button>
        <template v-else>
          <button
            v-if="
              activeDraw?.status === RaffleDrawStatus.PendingClaim ||
              activeDraw?.status === RaffleDrawStatus.Claimed
            "
            type="button"
            class="ms-btn ms-btn-sm ms-btn-success"
            :disabled="busy"
            data-testid="mark-raffle-handed-out-btn"
            @click="markHandedOut"
          >
            <CheckCircle2 :size="14" aria-hidden="true" />
            <span>Mark Token Handed Out</span>
          </button>
          <button
            type="button"
            class="ms-btn ms-btn-sm ms-btn-outline-danger"
            :disabled="busy"
            data-testid="void-raffle-draw-btn"
            @click="voidDraw"
          >
            Redraw / Void Unclaimed
          </button>
        </template>
      </div>
    </div>

    <div v-if="errorMessage" class="ms-alert ms-alert-danger py-2 text-xs mb-0">{{ errorMessage }}</div>

    <div v-if="activeDraw && isDrawActive" class="ms-subcard p-3">
      <div v-if="activeDraw.status === RaffleDrawStatus.Spinning" class="text-xs text-info font-semibold">
        Spinning on Stage Display&hellip; Auto-Advance paused.
      </div>
      <div v-else class="flex justify-between items-center flex-wrap gap-2">
        <div>
          <span class="font-mono text-accent font-bold mr-2">
            {{ formatTicket(activeDraw.winningTicketNumber) }}
          </span>
          <strong class="text-ink">{{ activeDraw.winnerDisplayName }}</strong>
          <span class="text-xs text-ink-muted ml-2">{{ activeDraw.winnerReasonLabel }}</span>
        </div>
        <span
          class="text-xs uppercase font-semibold"
          :class="
            activeDraw.status === RaffleDrawStatus.Claimed ? 'text-success' : 'text-accent'
          "
        >
          {{ activeDraw.status === RaffleDrawStatus.Claimed ? 'Claimed' : 'Pending Claim' }}
        </span>
      </div>
    </div>

    <div
      v-if="ledger && ledger.tickets.length > 0"
      class="overflow-auto max-h-[11rem]"
    >
      <table class="ms-table text-xs">
        <thead>
          <tr>
            <th class="text-left">Ticket</th>
            <th class="text-left">Player</th>
            <th class="text-left">Reason</th>
            <th class="text-right">Status</th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="ticket in ledger.tickets.slice(0, 25)" :key="ticket.ticketNumber">
            <td class="font-mono text-accent">{{ formatTicket(ticket.ticketNumber) }}</td>
            <td>{{ ticket.displayName }}</td>
            <td class="text-ink-muted">{{ ticket.reasonLabel }}</td>
            <td class="text-right text-ink-muted">{{ ticketStatusLabel(ticket.status) }}</td>
          </tr>
        </tbody>
      </table>
    </div>
  </section>
</template>
