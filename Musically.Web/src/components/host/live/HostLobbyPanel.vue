<script setup lang="ts">
import { Monitor, Volume2 } from '@lucide/vue';
import QRCode from 'qrcode';
import { computed, ref, watch } from 'vue';
import PaginatedLobbyRoster from '@/components/PaginatedLobbyRoster.vue';
import { useOptionalHostSession } from '@/composables/host/hostSessionContext';
import { useHostTransport } from '@/composables/host/useHostTransport';
import { LOBBY_PAGE_SIZE } from '@/composables/useLobbyRoster';
import type { PlayerSummaryDto } from '@/types/game';

const props = defineProps<{
  roomCode?: string;
  joinUrl?: string;
  eventTitle?: string | null;
  busyAction?: boolean;
  players?: PlayerSummaryDto[];
  activePlayerCount?: number;
  page?: number;
  totalPages?: number;
  pageSize?: number;
  displayConnectionCount?: number;
}>();

const emit = defineEmits<{
  (e: 'start-round-one'): void;
  (e: 'update:page', page: number): void;
}>();

const session = useOptionalHostSession();
const sessionTransport = session
  ? useHostTransport({
      hub: session.hub,
      roomCode: session.roomCode,
      status: session.live.status,
      currentRoundId: session.live.currentRoundId,
      isSummaryStage: session.live.isSummaryStage,
      requireHostToken: session.requireHostToken,
      setBusyAction: session.ui.setBusyAction,
      setErrorMessage: session.ui.setErrorMessage,
      setAudioErrorMessage: session.audio.setAudioErrorMessage,
      unlockFromGesture: session.audio.unlockFromGesture,
      resumePlayback: session.audio.resumePlayback,
      syncFromPauseEvent: session.audio.syncFromPauseEvent,
      fadeOutForNextStep: session.audio.fadeOutForNextStep,
      startUiTimer: session.audio.startUiTimer,
      stopSummaryTimer: session.summary.stopSummaryTimer,
    })
  : null;

const resolvedRoomCode = computed(() =>
  session ? (session.roomCode.value ?? '') : (props.roomCode ?? ''),
);
const resolvedJoinUrl = computed(() =>
  session ? session.stage.joinUrl.value : (props.joinUrl ?? ''),
);
const resolvedBusyAction = computed(() =>
  session ? session.ui.busyAction.value : Boolean(props.busyAction),
);
const resolvedPlayers = computed(() =>
  session ? session.lobby.lobbyPlayersPage.value : (props.players ?? []),
);
const resolvedActivePlayerCount = computed(() =>
  session ? session.live.activePlayerCount.value : (props.activePlayerCount ?? 0),
);
const resolvedPage = computed(() => (session ? session.lobby.lobbyPage.value : (props.page ?? 1)));
const resolvedTotalPages = computed(() =>
  session ? session.lobby.lobbyTotalPages.value : (props.totalPages ?? 1),
);
const resolvedPageSize = computed(() => props.pageSize ?? LOBBY_PAGE_SIZE);
const resolvedDisplayConnectionCount = computed(() =>
  session ? session.summary.displayConnectionCount.value : (props.displayConnectionCount ?? 0),
);
const isStageConnected = computed(() => resolvedDisplayConnectionCount.value > 0);

const resolvedEventTitle = computed(() => props.eventTitle?.trim() || null);
const qrCodeDataUrl = ref<string | null>(null);

watch(
  resolvedJoinUrl,
  async (url, _, onCleanup) => {
    let stale = false;
    onCleanup(() => {
      stale = true;
    });

    if (!url || typeof window === 'undefined') {
      qrCodeDataUrl.value = null;
      return;
    }

    try {
      const rendered = await QRCode.toDataURL(url, {
        width: 200,
        margin: 1,
        color: { dark: '#0f111a', light: '#ffffff' },
      });
      if (!stale) {
        qrCodeDataUrl.value = rendered;
      }
    } catch {
      if (!stale) {
        qrCodeDataUrl.value = null;
      }
    }
  },
  { immediate: true },
);

function handleStartRoundOne(): void {
  if (sessionTransport) {
    void sessionTransport.handleEnableAudioAndStart();
    return;
  }
  emit('start-round-one');
}

function handlePageUpdate(nextPage: number): void {
  if (session) {
    void session.lobby.loadLobbyPlayersPage(nextPage);
    return;
  }
  emit('update:page', nextPage);
}
</script>

<template>
  <div class="flex flex-col gap-3">
    <div
      v-if="resolvedEventTitle"
      class="ms-card px-4 py-2.5 flex items-center justify-between gap-2"
      data-testid="lobby-event-title"
    >
      <span class="text-xs font-semibold uppercase tracking-wide text-accent">Event</span>
      <span class="font-bold text-ink text-sm sm:text-base truncate">{{ resolvedEventTitle }}</span>
    </div>

    <div class="grid grid-cols-1 lg:grid-cols-12 gap-3">
    <div class="lg:col-span-5">
      <section class="ms-card p-4 text-center h-full flex flex-col justify-between gap-3">
        <div>
          <h2 class="text-lg font-bold mb-1">Invite Players</h2>
          <p class="text-ink-muted text-xs mb-3">
            Scan the QR code or share <code class="font-mono text-accent">/play/{{ resolvedRoomCode }}</code>
          </p>
          <div v-if="qrCodeDataUrl" class="ms-qr-frame mb-3">
            <img
              :src="qrCodeDataUrl"
              :alt="`QR code to join room ${resolvedRoomCode}`"
              width="200"
              height="200"
            />
          </div>
          <div class="text-xs text-ink-muted break-all">{{ resolvedJoinUrl }}</div>
        </div>

        <p class="text-xs text-ink-muted mb-0">
          Gameplay rules live in <strong class="text-ink">Game Rules</strong>; live speaker,
          auto-advance, reveal speed &amp; chat controls live in
          <strong class="text-ink">Show Controls</strong>.
        </p>

        <div v-if="!isStageConnected" class="ms-alert ms-alert-warning py-2 px-3 text-xs mb-0 flex items-center justify-center gap-1.5" data-testid="stage-required-alert">
          <Monitor :size="14" class="shrink-0" aria-hidden="true" />
          <span>Open the <strong>Stage Display</strong> before starting Round 1.</span>
        </div>

        <button
          type="button"
          class="ms-btn ms-btn-lg ms-btn-accent w-full"
          :disabled="resolvedBusyAction || !isStageConnected"
          data-testid="start-round-one-btn"
          @click="handleStartRoundOne"
        >
          <span v-if="resolvedBusyAction" class="ms-spinner w-4 h-4"></span>
          <Volume2 v-else :size="18" aria-hidden="true" />
          <span>Enable Audio &amp; Start Round 1</span>
        </button>
      </section>
    </div>

    <div class="lg:col-span-7">
      <section class="ms-card p-4 h-full">
        <PaginatedLobbyRoster
          :players="resolvedPlayers"
          :total-count="resolvedActivePlayerCount"
          :page="resolvedPage"
          :total-pages="resolvedTotalPages"
          :page-size="resolvedPageSize"
          empty-text="Waiting for players to scan the QR code or enter the room code..."
          @update:page="handlePageUpdate"
        />
      </section>
    </div>
    </div>
  </div>
</template>
