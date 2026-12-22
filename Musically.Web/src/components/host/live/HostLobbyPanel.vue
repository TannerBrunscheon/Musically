<script setup lang="ts">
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
  <div class="row g-3">
    <div class="col-12 col-lg-5">
      <section class="ms-card p-4 text-center h-100 d-flex flex-column justify-content-between gap-3">
        <div>
          <h2 class="h5 fw-bold mb-1">Invite Players</h2>
          <p class="text-secondary small mb-3">
            Scan the QR code or share <code>/play/{{ resolvedRoomCode }}</code>
          </p>
          <div v-if="qrCodeDataUrl" class="ms-qr-frame mb-3">
            <img
              :src="qrCodeDataUrl"
              :alt="`QR code to join room ${resolvedRoomCode}`"
              width="200"
              height="200"
            />
          </div>
          <div class="small text-secondary text-break">{{ resolvedJoinUrl }}</div>
        </div>

        <p class="small text-secondary mb-0">
          Scoring rules, reveal speed, speaker output &amp; auto-advance live in
          <strong>Settings</strong>.
        </p>

        <div v-if="!isStageConnected" class="alert alert-warning py-2 px-3 small mb-0" data-testid="stage-required-alert">
          <i class="bi bi-display me-1"></i>Open the <strong>Stage Display</strong> before starting Round 1.
        </div>

        <button
          type="button"
          class="btn btn-warning btn-lg fw-bold text-dark w-100"
          :disabled="resolvedBusyAction || !isStageConnected"
          data-testid="start-round-one-btn"
          @click="handleStartRoundOne"
        >
          <span v-if="resolvedBusyAction" class="spinner-border spinner-border-sm me-2"></span>
          <i v-else class="bi bi-volume-up-fill me-2"></i>Enable Audio &amp; Start Round 1
        </button>
      </section>
    </div>

    <div class="col-12 col-lg-7">
      <section class="ms-card p-4 h-100">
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
</template>
