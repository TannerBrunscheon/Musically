<script setup lang="ts">
import RevealBoard from '@/components/RevealBoard.vue';
import { type HostAudioStatus, RoomStatus } from '@/types/game';
import { formatDurationMs } from '@/utils/maskUtils';

defineProps<{
  status: RoomStatus;
  timeRemainingMs: number;
  progressPercent: number;
  currentTitleMask: string;
  currentArtistMask: string;
  audioStatus: HostAudioStatus;
}>();
</script>

<template>
  <div class="mx-auto w-100" style="max-width: 60rem">
    <section class="ms-card p-4">
      <div class="d-flex justify-content-between align-items-center mb-2">
        <span class="small text-uppercase text-secondary fw-semibold">
          <i class="bi bi-eye me-1"></i>Live Player Reveal Board
        </span>
        <span class="fw-bold font-monospace">
          {{ formatDurationMs(timeRemainingMs) }} left
        </span>
      </div>

      <div class="progress bg-dark mb-3" style="height: 0.5rem">
        <div
          class="progress-bar"
          :class="status === RoomStatus.Paused ? 'bg-warning' : 'bg-info'"
          role="progressbar"
          :style="{ width: `${progressPercent}%` }"
          :aria-valuenow="progressPercent"
          aria-valuemin="0"
          aria-valuemax="100"
        ></div>
      </div>

      <div v-if="status === RoomStatus.Buffering" class="text-center py-4 text-secondary">
        <div class="spinner-border text-warning mb-2" role="status"></div>
        <div>Buffering track on host speakers...</div>
      </div>

      <template v-else>
        <div v-if="status === RoomStatus.Paused" class="alert alert-warning py-2 small mb-3">
          <i class="bi bi-pause-circle-fill me-1"></i>
          Round paused — guesses are locked until host audio resumes.
        </div>
        <div class="d-flex flex-column gap-3">
          <div>
            <div class="small text-uppercase text-secondary fw-semibold mb-1">
              <i class="bi bi-music-note me-1"></i>Song Title
            </div>
            <RevealBoard
              :mask="currentTitleMask"
              label="Song title reveal board"
              :is-paused="status === RoomStatus.Paused"
            />
          </div>
          <div>
            <div class="small text-uppercase text-secondary fw-semibold mb-1">
              <i class="bi bi-person-fill me-1"></i>Artist
            </div>
            <RevealBoard
              :mask="currentArtistMask"
              label="Artist reveal board"
              :is-paused="status === RoomStatus.Paused"
            />
          </div>
        </div>
      </template>

      <div class="d-flex justify-content-between align-items-center mt-3 small text-secondary">
        <span><i class="bi bi-speaker me-1"></i>Audio: {{ audioStatus }}</span>
        <span><i class="bi bi-broadcast me-1"></i>2s Sync Heartbeat Active</span>
      </div>
    </section>
  </div>
</template>
