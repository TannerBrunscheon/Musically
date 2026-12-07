<script setup lang="ts">
import QRCode from 'qrcode';
import { ref, watch } from 'vue';
import PaginatedLobbyRoster from '@/components/PaginatedLobbyRoster.vue';
import type { PlayerSummaryDto } from '@/types/game';
import { MAX_SUMMARY_DURATION_MS, MIN_SUMMARY_DURATION_MS } from '@/utils/maskUtils';

const props = defineProps<{
  roomCode: string;
  joinUrl: string;
  busyAction: boolean;
  players: PlayerSummaryDto[];
  activePlayerCount: number;
  page: number;
  totalPages: number;
  pageSize: number;
}>();

const emit = defineEmits<{
  (e: 'auto-advance-change'): void;
  (e: 'start-round-one'): void;
  (e: 'update:page', page: number): void;
}>();

const autoAdvanceEnabled = defineModel<boolean>('autoAdvanceEnabled', { required: true });
const summaryDelaySeconds = defineModel<number>('summaryDelaySeconds', { required: true });

const qrCodeDataUrl = ref<string | null>(null);

watch(
  () => props.joinUrl,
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
</script>

<template>
  <div class="row g-3">
    <div class="col-12 col-lg-5">
      <section class="ms-card p-4 text-center h-100 d-flex flex-column justify-content-between gap-3">
        <div>
          <h2 class="h5 fw-bold mb-1">Invite Players</h2>
          <p class="text-secondary small mb-3">
            Scan the QR code or share <code>/play/{{ roomCode }}</code>
          </p>
          <div v-if="qrCodeDataUrl" class="ms-qr-frame mb-3">
            <img
              :src="qrCodeDataUrl"
              :alt="`QR code to join room ${roomCode}`"
              width="200"
              height="200"
            />
          </div>
          <div class="small text-secondary text-break">{{ joinUrl }}</div>
        </div>

        <div class="ms-subcard p-3 text-start">
          <div class="form-check form-switch">
            <input
              id="lobbyAutoAdvance"
              v-model="autoAdvanceEnabled"
              class="form-check-input"
              type="checkbox"
              role="switch"
              @change="emit('auto-advance-change')"
            />
            <label class="form-check-label fw-semibold" for="lobbyAutoAdvance">
              Auto-Advance Summary
            </label>
          </div>
          <div v-if="autoAdvanceEnabled" class="mt-2">
            <label class="small text-secondary d-flex justify-content-between mb-1">
              <span>Summary Delay</span>
              <span class="text-light">{{ summaryDelaySeconds }}s</span>
            </label>
            <input
              v-model.number="summaryDelaySeconds"
              type="range"
              :min="MIN_SUMMARY_DURATION_MS / 1000"
              :max="MAX_SUMMARY_DURATION_MS / 1000"
              step="1"
              class="form-range"
              @change="emit('auto-advance-change')"
            />
          </div>
        </div>

        <button
          type="button"
          class="btn btn-warning btn-lg fw-bold text-dark w-100"
          :disabled="busyAction"
          @click="emit('start-round-one')"
        >
          <span v-if="busyAction" class="spinner-border spinner-border-sm me-2"></span>
          <i v-else class="bi bi-volume-up-fill me-2"></i>Enable Audio &amp; Start Round 1
        </button>
      </section>
    </div>

    <div class="col-12 col-lg-7">
      <section class="ms-card p-4 h-100">
        <PaginatedLobbyRoster
          :players="players"
          :total-count="activePlayerCount"
          :page="page"
          :total-pages="totalPages"
          :page-size="pageSize"
          empty-text="Waiting for players to scan the QR code or enter the room code..."
          @update:page="emit('update:page', $event)"
        />
      </section>
    </div>
  </div>
</template>
