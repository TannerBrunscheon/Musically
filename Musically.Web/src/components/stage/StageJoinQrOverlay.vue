<script setup lang="ts">
import QRCode from 'qrcode';
import { onBeforeUnmount, onMounted, shallowRef, useTemplateRef, watch } from 'vue';

const { roomCode, joinUrl } = defineProps<{
  roomCode: string;
  joinUrl: string;
}>();

const qrCodeDataUrl = shallowRef<string | null>(null);
const dialogRef = useTemplateRef<HTMLDialogElement>('dialogRef');

onMounted(() => {
  const el = dialogRef.value;
  if (el && !el.open && typeof el.showModal === 'function') {
    el.showModal();
  }
});

onBeforeUnmount(() => {
  const el = dialogRef.value;
  if (el?.open && typeof el.close === 'function') {
    el.close();
  }
});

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
  <dialog
    ref="dialogRef"
    class="stage-qr-overlay"
    aria-label="Join Room QR Overlay"
    data-testid="stage-join-qr-overlay"
    @cancel.prevent
  >
    <div class="stage-qr-center">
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
  </dialog>
</template>

<style scoped>
.stage-qr-overlay {
  margin: 0;
  padding: 1.5rem;
  border: 0;
  width: 100%;
  height: 100%;
  max-width: 100%;
  max-height: 100%;
  background: transparent;
}

.stage-qr-overlay::backdrop {
  background: rgba(9, 11, 20, 0.88);
  backdrop-filter: blur(8px);
}

.stage-qr-center {
  display: flex;
  align-items: center;
  justify-content: center;
  width: 100%;
  height: 100%;
}

.stage-qr-card {
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: 1.25rem;
  padding: 2.5rem 3rem;
  border-radius: 1.25rem;
  background: rgba(23, 21, 31, 0.98);
  border: 1px solid rgba(222, 15, 87, 0.5);
  box-shadow: 0 24px 64px rgba(0, 0, 0, 0.55);
  text-align: center;
}

.stage-qr-eyebrow {
  font-size: 0.9rem;
  font-weight: 700;
  letter-spacing: 0.14em;
  text-transform: uppercase;
  color: var(--color-accent-text, #ff5c8d);
}

.stage-qr-code {
  font-family: var(--font-mono, ui-monospace, monospace);
  font-size: clamp(2.5rem, 1.5rem + 4vw, 4.5rem);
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
