<script setup lang="ts">
import ChunkedLeaderboardReveal from '@/components/ChunkedLeaderboardReveal.vue';
import LeaderboardPanel from '@/components/LeaderboardPanel.vue';
import { type PlayerSummaryDto, RoomStatus, type RoundSummaryInfo } from '@/types/game';
import { MAX_SUMMARY_DURATION_MS, MIN_SUMMARY_DURATION_MS } from '@/utils/maskUtils';

defineProps<{
  status: RoomStatus;
  gameRoundNumber: number;
  roundNumber: number;
  totalRounds: number;
  songNumber: number;
  effectiveSongsInRound: number;
  hasMoreSongsInRound: boolean;
  isFinalRound: boolean;
  roundSummary: RoundSummaryInfo | null;
  primaryBoardTitle: string;
  secondaryBoardTitle: string;
  primaryBoardPlayers: PlayerSummaryDto[];
  secondaryBoardPlayers: PlayerSummaryDto[];
  summaryRemainingMs: number;
  busyAction: boolean;
}>();

const emit = defineEmits<{
  (e: 'auto-advance-change'): void;
  (e: 'next-song'): void;
  (e: 'next-round'): void;
  (e: 'finish-game'): void;
  (e: 'play-again'): void;
  (e: 'reveal-complete'): void;
}>();

const autoAdvanceEnabled = defineModel<boolean>('autoAdvanceEnabled', { required: true });
const summaryDelaySeconds = defineModel<number>('summaryDelaySeconds', { required: true });
</script>

<template>
  <!-- SONG SUMMARY / ROUND SUMMARY -->
  <div v-if="status === RoomStatus.SongSummary || status === RoomStatus.RoundSummary" class="row g-3">
    <div class="col-12 col-lg-5 d-flex flex-column gap-3">
      <section class="ms-card p-4">
        <div class="small text-uppercase text-warning fw-semibold mb-2">
          {{
            status === RoomStatus.SongSummary
              ? `Now Playing — Round ${gameRoundNumber || 1}, Song ${songNumber || 1} Answer`
              : `Now Playing — Round ${gameRoundNumber || roundNumber} Final Song Answer`
          }}
        </div>
        <div class="d-flex align-items-center gap-3 mb-3">
          <img
            v-if="roundSummary?.albumArtUrl"
            :src="roundSummary.albumArtUrl"
            :alt="roundSummary.title"
            class="ms-album-art"
          />
          <div v-else class="ms-album-placeholder">
            <i class="bi bi-music-note-beamed fs-2 text-warning"></i>
          </div>
          <div class="min-w-0">
            <h2 class="h4 fw-bold mb-1 text-truncate">{{ roundSummary?.title || 'Track Complete' }}</h2>
            <div class="text-secondary text-truncate">{{ roundSummary?.artist || '' }}</div>
          </div>
        </div>

        <div class="ms-subcard p-3 mb-3">
          <div class="form-check form-switch">
            <input
              id="summaryAutoAdvance"
              v-model="autoAdvanceEnabled"
              class="form-check-input"
              type="checkbox"
              role="switch"
              @change="emit('auto-advance-change')"
            />
            <label class="form-check-label fw-semibold" for="summaryAutoAdvance">
              Auto-Advance
            </label>
          </div>
          <div v-if="autoAdvanceEnabled" class="mt-2 small text-info">
            <i class="bi bi-hourglass-split me-1"></i>
            Advancing automatically in {{ Math.ceil(summaryRemainingMs / 1000) }}s (holds until reveal finishes)...
          </div>
          <div v-if="autoAdvanceEnabled" class="mt-2">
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

        <div class="d-flex flex-column gap-2">
          <button
            v-if="hasMoreSongsInRound"
            type="button"
            class="btn btn-warning btn-lg fw-bold text-dark"
            :disabled="busyAction"
            @click="emit('next-song')"
          >
            <span v-if="busyAction" class="spinner-border spinner-border-sm me-2"></span>
            <i v-else class="bi bi-skip-forward-fill me-2"></i>Next Song ({{ songNumber + 1 }} /
            {{ effectiveSongsInRound }})
          </button>
          <button
            v-else-if="!isFinalRound"
            type="button"
            class="btn btn-warning btn-lg fw-bold text-dark"
            :disabled="busyAction"
            @click="emit('next-round')"
          >
            <span v-if="busyAction" class="spinner-border spinner-border-sm me-2"></span>
            <i v-else class="bi bi-skip-forward-fill me-2"></i>Next Round ({{
              (gameRoundNumber || roundNumber) + 1
            }}
            / {{ totalRounds }})
          </button>
          <button
            type="button"
            class="btn btn-lg fw-bold"
            :class="isFinalRound ? 'btn-warning text-dark' : 'btn-outline-light'"
            :disabled="busyAction"
            @click="emit('finish-game')"
          >
            <i class="bi bi-flag-fill me-2"></i>Finish Game
          </button>
        </div>
      </section>

      <section class="ms-card p-4">
        <LeaderboardPanel
          :players="primaryBoardPlayers"
          :title="primaryBoardTitle"
          :max-entries="Math.max(15, primaryBoardPlayers.length)"
          show-last-round-points
        />
      </section>
    </div>

    <div class="col-12 col-lg-7">
      <section class="ms-card p-4 h-100">
        <ChunkedLeaderboardReveal
          :players="secondaryBoardPlayers"
          :title="secondaryBoardTitle"
          @reveal-complete="emit('reveal-complete')"
        />
      </section>
    </div>
  </div>

  <!-- FINISHED -->
  <section
    v-else-if="status === RoomStatus.Finished"
    class="ms-card p-4 p-md-5 d-flex flex-column gap-4"
  >
    <div class="d-flex justify-content-between align-items-center flex-wrap gap-3">
      <div>
        <span class="badge text-bg-warning text-dark mb-2">Game Complete</span>
        <h2 class="h3 fw-bold mb-0">
          Final Standings ({{ totalRounds }} Round{{ totalRounds === 1 ? '' : 's' }})
        </h2>
      </div>
      <button type="button" class="btn btn-warning fw-bold text-dark px-4" @click="emit('play-again')">
        <i class="bi bi-arrow-counterclockwise me-2"></i>Play Again
      </button>
    </div>

    <div class="row g-3">
      <div class="col-12 col-lg-5">
        <div class="ms-subcard p-3 h-100">
          <LeaderboardPanel
            :players="primaryBoardPlayers"
            :title="primaryBoardTitle"
            :max-entries="Math.max(15, primaryBoardPlayers.length)"
            show-last-round-points
          />
        </div>
      </div>
      <div class="col-12 col-lg-7">
        <div class="ms-subcard p-3 h-100">
          <ChunkedLeaderboardReveal
            :players="secondaryBoardPlayers"
            :title="secondaryBoardTitle"
            show-podium-on-complete
            empty-text="No players scored in this game."
          />
        </div>
      </div>
    </div>
  </section>
</template>
