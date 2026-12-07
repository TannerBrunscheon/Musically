<script setup lang="ts">
import type { AudioOutputDeviceOption, HostAudioStatus, MusicProviderType } from '@/types/game';

defineProps<{
  stageUrl: string;
  copiedStageLink: boolean;
  busyAction: boolean;
  playbackProvider: MusicProviderType;
  audioStatus: HostAudioStatus;
  canSelectSpeaker: boolean;
  outputDevices: AudioOutputDeviceOption[];
  selectedOutputDeviceId: string;
}>();

const emit = defineEmits<{
  'open-stage': [];
  'copy-stage-link': [];
  'regenerate-stage-link': [];
  'select-speaker': [deviceId: string];
  'refresh-speakers': [];
}>();

function onSpeakerChange(event: Event): void {
  const target = event.target as HTMLSelectElement | null;
  if (target) {
    emit('select-speaker', target.value);
  }
}
</script>

<template>
  <section class="ms-card p-3">
    <div class="row g-3 align-items-center">
      <div class="col-12 col-lg-7">
        <div class="d-flex flex-wrap align-items-center gap-2">
          <span class="small text-secondary fw-semibold me-1">Stage Display</span>
          <button
            type="button"
            class="btn btn-sm btn-warning fw-semibold text-dark"
            :disabled="busyAction"
            @click="emit('open-stage')"
          >
            Open Stage Display
          </button>
          <button
            type="button"
            class="btn btn-sm ms-btn-ghost"
            :disabled="busyAction || !stageUrl"
            @click="emit('copy-stage-link')"
          >
            {{ copiedStageLink ? 'Stage Link Copied' : 'Copy Stage Link' }}
          </button>
          <button
            type="button"
            class="btn btn-sm ms-btn-ghost"
            :disabled="busyAction"
            title="Rotate display token and immediately disconnect prior Stage screens"
            @click="emit('regenerate-stage-link')"
          >
            Regenerate Display Link
          </button>
        </div>
        <div class="small text-secondary mt-1">
          Silent read-only TV screen &middot; audio plays strictly from this Host Console.
        </div>
      </div>

      <div class="col-12 col-lg-5">
        <div class="d-flex flex-wrap align-items-center justify-content-lg-end gap-2 small">
          <span class="text-secondary fw-semibold">Speaker</span>

          <template v-if="canSelectSpeaker">
            <select
              aria-label="Host audio output speaker"
              class="form-select form-select-sm bg-dark text-light border-secondary w-auto"
              style="max-width: 15rem"
              :value="selectedOutputDeviceId"
              @change="onSpeakerChange"
            >
              <option v-if="outputDevices.length === 0" value="default">
                System Default Speaker
              </option>
              <option
                v-for="device in outputDevices"
                :key="device.deviceId"
                :value="device.deviceId"
              >
                {{ device.label }}
              </option>
            </select>
            <button
              type="button"
              class="btn btn-sm ms-btn-ghost"
              title="Refresh audio output devices"
              aria-label="Refresh audio output devices"
              @click="emit('refresh-speakers')"
            >
              Refresh
            </button>
          </template>

          <span
            v-else
            class="text-light"
            :title="
              playbackProvider === 'spotify'
                ? 'Spotify Web Playback SDK outputs through your OS default audio device'
                : 'Your browser manages speaker routing at the OS level'
            "
          >
            Managed by OS
          </span>

          <span class="text-secondary">&middot; {{ audioStatus }}</span>
        </div>
      </div>
    </div>
  </section>
</template>
