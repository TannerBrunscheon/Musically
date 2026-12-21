<script setup lang="ts">
import QRCode from 'qrcode';
import { shallowRef, watch } from 'vue';

const { roomCode, joinUrl } = defineProps<{
  roomCode: string;
  joinUrl: string;
}>();

const qrCodeDataUrl = shallowRef<string | null>(null);

watch(
  () => joinUrl,
  async (url, _prev, onCleanup) => {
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
        width: 280,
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
  <div
    class="stage-qr-overlay"
    role="dialog"
    aria-modal="true"
    aria-label="Join Room QR Overlay"
    data-testid="stage-join-qr-overlay"
  >
    <div class="stage-qr-card">
      <div class="stage-qr-eyebrow">Join the Game</div>
      <div class="stage-qr-code">{{ roomCode }}</div>
      <div v-if="qrCodeDataUrl" class="ms-qr-frame stage-qr-frame">
        <img
          :src="qrCodeDataUrl"
          :alt="`QR code to join room ${roomCode}`"
          width="280"
          height="280"
        />
      </div>
      <p class="stage-qr-hint">
        Scan to play or visit <strong>/play/{{ roomCode }}</strong>
      </p>
    </div>
  </div>
</template>

<style scoped>
.stage-qr-overlay {
  position: fixed;
  inset: 0;
  z-index: 1050;
  display: flex;
  align-items: center;
  justify-content: center;
  padding: 1.5rem;
  background: rgba(9, 11, 20, 0.88);
  backdrop-filter: blur(8px);
}

.stage-qr-card {
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: 1.25rem;
  padding: 2.5rem 3rem;
  border-radius: 1.25rem;
  background: rgba(20, 24, 42, 0.96);
  border: 1px solid rgba(255, 193, 7, 0.35);
  box-shadow: 0 24px 64px rgba(0, 0, 0, 0.55);
  text-align: center;
}

.stage-qr-eyebrow {
  font-size: 0.9rem;
  font-weight: 700;
  letter-spacing: 0.14em;
  text-transform: uppercase;
  color: var(--bs-warning, #ffc107);
}

.stage-qr-code {
  font-family: var(--bs-font-monospace, monospace);
  font-size: clamp(2.5rem, 6vw, 4.5rem);
  font-weight: 800;
  letter-spacing: 0.25rem;
  line-height: 1;
  color: #fff;
}

.stage-qr-frame {
  padding: 0.75rem;
  background: #fff;
  border-radius: 0.75rem;
}

.stage-qr-hint {
  margin: 0;
  font-size: 1.05rem;
  color: rgba(255, 255, 255, 0.78);
}
</style>
