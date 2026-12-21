<script setup lang="ts">
import { computed } from 'vue';
import { useRoute } from 'vue-router';
import LeaderboardPanel from '@/components/LeaderboardPanel.vue';
import RevealBoard from '@/components/RevealBoard.vue';
import { REPLAY_SPEED_OPTIONS, useRoomReplay } from '@/composables/replay/useRoomReplay';
import { ScoringMode } from '@/types/game';
import {
  GameTapeEventKind,
  type ReplayFeedEntry,
  type ReplayTimelineSegment,
} from '@/types/replay';
import { formatDurationMs } from '@/utils/maskUtils';

const route = useRoute();
const roomCode = computed(() =>
  typeof route.params.roomCode === 'string' ? route.params.roomCode.trim().toUpperCase() : '',
);

const player = useRoomReplay(roomCode);

const scoringModeLabel = computed(() =>
  player.replay.value?.scoringMode === ScoringMode.Relative ? 'Relative Rollup' : 'Absolute Rollup',
);

const activeRoundLabel = computed(() => {
  const round = player.frame.value?.activeRound;
  if (!round) {
    return 'Waiting for Round 1';
  }

  return `Round ${round.gameRoundNumber} · Song ${round.songNumber}`;
});

function handleScrubInput(event: Event): void {
  const target = event.target as HTMLInputElement | null;
  if (!target) {
    return;
  }

  player.seekTo(Number(target.value));
}

function segmentBarClass(segment: ReplayTimelineSegment): string[] {
  if (segment.kind === 'intermission') {
    return ['ms-replay-seg--gap'];
  }

  const classes = [`ms-replay-seg--song-${segment.colorVariant}`];
  if (player.frame.value?.activeRound?.roundId === segment.roundId) {
    classes.push('ms-replay-seg--active');
  }
  return classes;
}

function markerTickClass(kind: 'song_end' | 'round_end' | 'finish'): string {
  if (kind === 'round_end' || kind === 'finish') {
    return 'ms-replay-marker--round-end';
  }
  return 'ms-replay-marker--song-end';
}

function feedDeltaClass(entry: ReplayFeedEntry): string {
  if (entry.tone === 'success') {
    return 'text-success';
  }
  if (entry.tone === 'warning') {
    return 'text-warning';
  }
  if (entry.tone === 'danger') {
    return 'text-danger';
  }
  if (entry.tone === 'info') {
    return 'text-info';
  }
  return 'ms-replay-muted';
}

defineExpose({ player });
</script>

<template>
  <div class="container py-4">
    <div class="ms-card p-3 p-md-4 mb-3">
      <div class="d-flex justify-content-between align-items-baseline flex-wrap gap-2">
        <div>
          <h1 class="h4 fw-bold mb-1">
            {{
              player.replay.value
                ? `${player.playedRoundsCount.value} Round${player.playedRoundsCount.value === 1 ? '' : 's'} Played · ${player.replay.value.playedSongsCount} Song${player.replay.value.playedSongsCount === 1 ? '' : 's'}`
                : 'Game Replay'
            }}
          </h1>
          <div class="small ms-replay-muted">
            <span v-if="roomCode" class="font-monospace">Room {{ roomCode }}</span>
            <span v-if="player.replay.value"> &middot; {{ scoringModeLabel }}</span>
          </div>
        </div>
      </div>
    </div>

    <section
      v-if="player.loading.value"
      class="ms-card p-5 text-center"
    >
      <div class="spinner-border text-warning mb-3" role="status"></div>
      <h2 class="h5 fw-bold mb-1">Loading Game Tape...</h2>
      <p class="ms-replay-muted small mb-0">
        Reconstructing reveals and standings for {{ roomCode }}.
      </p>
    </section>

    <section
      v-else-if="player.loadState.value === 'not_finished'"
      class="ms-card p-4 p-md-5 text-center"
    >
      <h2 class="h4 fw-bold mb-2">Replay Locked Until Game Ends</h2>
      <p class="ms-replay-muted mb-3">
        {{ player.errorMessage.value || 'This room is still in progress. Check back once Final Results are shown.' }}
      </p>
      <button type="button" class="btn btn-warning fw-bold text-dark" @click="player.reload">
        <i class="bi bi-arrow-clockwise me-1"></i>Check Again
      </button>
    </section>

    <section
      v-else-if="player.errorMessage.value || !player.replay.value || !player.frame.value"
      class="ms-card p-4 p-md-5 text-center"
    >
      <h2 class="h4 fw-bold mb-2">Replay Unavailable</h2>
      <p class="ms-replay-muted mb-0">
        {{ player.errorMessage.value || 'This room replay could not be found.' }}
      </p>
    </section>

    <template v-else>
      <section class="ms-card p-3 p-md-4 mb-3">
        <div class="d-flex justify-content-between align-items-center flex-wrap gap-2 mb-3">
          <div class="d-flex align-items-center gap-2">
            <button
              type="button"
              class="btn btn-warning fw-bold text-dark px-3"
              aria-label="Toggle replay playback"
              @click="player.togglePlay"
            >
              <i :class="player.isPlaying.value ? 'bi bi-pause-fill me-1' : 'bi bi-play-fill me-1'"></i>
              {{ player.isPlaying.value ? 'Pause' : 'Play' }}
            </button>

            <div class="btn-group btn-group-sm" role="group" aria-label="Playback speed">
              <button
                v-for="mult in REPLAY_SPEED_OPTIONS"
                :key="mult"
                type="button"
                class="btn"
                :class="player.speed.value === mult ? 'btn-light text-dark fw-bold' : 'ms-btn-ghost'"
                @click="player.setSpeed(mult)"
              >
                {{ mult }}x
              </button>
            </div>
          </div>

          <div class="font-monospace small ms-replay-muted">
            <span class="text-light fw-semibold">{{ formatDurationMs(player.playheadMs.value) }}</span>
            <span> / {{ formatDurationMs(player.totalDurationMs.value) }}</span>
          </div>
        </div>

        <div class="ms-replay-scrubber-wrap">
          <input
            type="range"
            class="form-range ms-replay-range mb-1"
            min="0"
            :max="Math.max(1, player.totalDurationMs.value)"
            :value="player.playheadMs.value"
            aria-label="Replay timeline scrubber"
            @input="handleScrubInput"
          />

          <div
            v-if="player.segments.value.length > 0"
            class="ms-replay-segments"
            aria-label="Played round and break timeline bars"
          >
            <button
              v-for="seg in player.segments.value"
              :key="seg.id"
              type="button"
              class="ms-replay-seg"
              :class="segmentBarClass(seg)"
              :style="{ left: `${seg.leftPercent}%`, width: `${seg.widthPercent}%` }"
              :title="`${seg.label} (${formatDurationMs(seg.startMs)} - ${formatDurationMs(seg.endMs)})`"
              @click="player.seekTo(seg.startMs)"
            >
              <span v-if="seg.widthPercent >= 9" class="ms-replay-seg-label">{{ seg.label }}</span>
            </button>

            <button
              v-for="marker in player.markers.value"
              :key="marker.sequence"
              type="button"
              class="ms-replay-marker"
              :class="markerTickClass(marker.kind)"
              :style="{ left: `${marker.percent}%` }"
              :title="marker.label"
              :aria-label="marker.label"
              @click="player.seekTo(marker.replayOffsetMs)"
            ></button>
          </div>
        </div>
      </section>

      <section class="ms-card p-3 p-md-4 mb-3">
        <div class="d-flex justify-content-between align-items-center flex-wrap gap-2 mb-3">
          <div class="fw-semibold text-light">
            <span>{{ activeRoundLabel }}</span>
            <span v-if="player.frame.value.isPaused" class="text-warning ms-2">&middot; Paused</span>
            <span v-else-if="player.frame.value.isRoundCompleted" class="text-success ms-2">
              &middot; Completed
            </span>
          </div>
          <span
            v-if="player.frame.value.activeRound"
            class="small font-monospace ms-replay-muted"
          >
            Song {{ formatDurationMs(player.frame.value.songElapsedMs) }} /
            {{ formatDurationMs(player.frame.value.activeRound.durationMs) }}
          </span>
        </div>

        <div
          v-if="player.frame.value.isRoundCompleted && player.frame.value.activeRound"
          class="ms-subcard p-3 mb-3 d-flex align-items-center gap-3"
        >
          <img
            v-if="player.frame.value.activeRound.albumArtUrl"
            :src="player.frame.value.activeRound.albumArtUrl"
            :alt="player.frame.value.activeRound.cleanTitle"
            class="ms-album-art"
          />
          <div v-else class="ms-album-placeholder">
            <i class="bi bi-music-note-beamed fs-2 text-warning"></i>
          </div>
          <div class="min-w-0">
            <div class="small text-uppercase text-success fw-semibold">Answer</div>
            <div class="h5 fw-bold mb-0 text-truncate">{{ player.frame.value.activeRound.cleanTitle }}</div>
            <div class="ms-replay-muted text-truncate">{{ player.frame.value.activeRound.artistName }}</div>
          </div>
        </div>

        <div class="d-flex flex-column gap-3">
          <div>
            <div class="small ms-replay-muted mb-1">Title Reveal</div>
            <RevealBoard
              :mask="player.frame.value.titleMask"
              label="Replay title reveal board"
              :is-paused="player.frame.value.isPaused"
              :solved="player.frame.value.isRoundCompleted"
            />
          </div>
          <div>
            <div class="small ms-replay-muted mb-1">Artist Reveal</div>
            <RevealBoard
              :mask="player.frame.value.artistMask"
              label="Replay artist reveal board"
              :is-paused="player.frame.value.isPaused"
              :solved="player.frame.value.isRoundCompleted"
              compact
            />
          </div>
        </div>
      </section>

      <div class="row g-3">
        <div class="col-12 col-lg-5">
          <section class="ms-card p-3 p-md-4 h-100">
            <div class="d-flex justify-content-between align-items-center mb-3">
              <h2 class="h6 text-light fw-semibold mb-0">Timeline Feed</h2>
              <span class="small font-monospace ms-replay-muted">{{ player.frame.value.feed.length }}</span>
            </div>

            <p v-if="player.frame.value.feed.length === 0" class="ms-replay-muted small mb-0">
              Press Play or scrub forward to watch solves and round milestones.
            </p>

            <ul v-else class="list-group list-group-flush ms-replay-feed">
              <li
                v-for="item in player.frame.value.feed"
                :key="item.sequence"
                class="list-group-item bg-transparent text-light px-0 py-2 d-flex justify-content-between align-items-center gap-2 ms-replay-feed-item"
              >
                <div class="min-w-0">
                  <div class="fw-semibold text-truncate">{{ item.headline }}</div>
                  <div class="small ms-replay-muted">
                    <span class="font-monospace me-1">{{ formatDurationMs(item.replayOffsetMs) }}</span>
                    <span>&middot; {{ item.detail }}</span>
                  </div>
                </div>
                <span
                  v-if="item.badgeText"
                  class="font-monospace fw-semibold flex-shrink-0"
                  :class="feedDeltaClass(item)"
                >
                  {{ item.badgeText }}
                </span>
                <span
                  v-else-if="item.kind === GameTapeEventKind.RoundStarted"
                  class="small fw-semibold text-info flex-shrink-0"
                >
                  Start
                </span>
              </li>
            </ul>
          </section>
        </div>

        <div class="col-12 col-lg-7">
          <section class="ms-card p-3 p-md-4 h-100">
            <LeaderboardPanel
              :players="player.frame.value.leaderboard"
              title="Leaderboard Progression"
              :max-entries="Math.max(15, player.frame.value.leaderboard.length)"
              show-last-song-points
              show-podium
              empty-text="No leaderboard entries recorded."
            />
          </section>
        </div>
      </div>
    </template>
  </div>
</template>

<style scoped>
.ms-replay-muted {
  color: var(--ms-silver);
}

.ms-replay-scrubber-wrap {
  position: relative;
}

.ms-replay-segments {
  position: relative;
  height: 1.5rem;
  border-radius: 0.35rem;
  background-color: rgba(255, 255, 255, 0.05);
  border: 1px solid var(--ms-border);
  overflow: visible;
}

.ms-replay-seg {
  position: absolute;
  top: 0;
  bottom: 0;
  border: 0;
  padding: 0 0.35rem;
  display: flex;
  align-items: center;
  justify-content: center;
  overflow: hidden;
  cursor: pointer;
  color: #f8fafc;
  font-size: 0.72rem;
  font-weight: 600;
  opacity: 0.78;
  transition: opacity 120ms ease;
}

.ms-replay-seg:hover,
.ms-replay-seg--active {
  opacity: 1;
}

.ms-replay-seg--active {
  box-shadow: inset 0 0 0 1px rgba(255, 255, 255, 0.55);
}

.ms-replay-seg--gap {
  background-color: rgba(148, 163, 184, 0.16);
  color: var(--ms-silver);
}

.ms-replay-seg--song-0 {
  background-color: rgba(99, 102, 241, 0.52);
}

.ms-replay-seg--song-1 {
  background-color: rgba(20, 184, 166, 0.52);
}

.ms-replay-seg--song-2 {
  background-color: rgba(245, 158, 11, 0.5);
}

.ms-replay-seg--song-3 {
  background-color: rgba(168, 85, 247, 0.5);
}

.ms-replay-seg-label {
  white-space: nowrap;
  text-overflow: ellipsis;
  overflow: hidden;
}

.ms-replay-marker {
  position: absolute;
  top: -0.25rem;
  bottom: -0.25rem;
  width: 0.28rem;
  padding: 0;
  border: 0;
  border-radius: 999px;
  transform: translateX(-50%);
  cursor: pointer;
  z-index: 2;
}

.ms-replay-marker--song-end {
  background-color: rgba(255, 255, 255, 0.72);
}

.ms-replay-marker--round-end {
  width: 0.36rem;
  background-color: var(--ms-gold);
}

.ms-replay-feed-item {
  border-color: var(--ms-border) !important;
}

.ms-replay-feed-item:last-child {
  border-bottom: 0 !important;
}
</style>
