<script setup lang="ts">
import { Music, Pause, Play, RefreshCw } from '@lucide/vue';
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
    return 'text-accent';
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
  <div class="max-w-6xl mx-auto py-2 w-full">
    <div class="ms-card p-4 md:p-5 mb-3">
      <div class="flex justify-between items-baseline flex-wrap gap-2">
        <div>
          <h1 class="text-xl font-bold mb-1">
            {{
              player.replay.value
                ? `${player.playedRoundsCount.value} Round${player.playedRoundsCount.value === 1 ? '' : 's'} Played · ${player.replay.value.playedSongsCount} Song${player.replay.value.playedSongsCount === 1 ? '' : 's'}`
                : 'Game Replay'
            }}
          </h1>
          <div class="text-xs ms-replay-muted">
            <span v-if="roomCode" class="font-mono">Room {{ roomCode }}</span>
            <span v-if="player.replay.value"> &middot; {{ scoringModeLabel }}</span>
          </div>
        </div>
      </div>
    </div>

    <section
      v-if="player.loading.value"
      class="ms-card p-8 text-center"
    >
      <div class="ms-spinner text-accent mb-3 w-7 h-7" role="status"></div>
      <h2 class="text-lg font-bold mb-1">Loading Game Tape...</h2>
      <p class="ms-replay-muted text-xs mb-0">
        Reconstructing reveals and standings for {{ roomCode }}.
      </p>
    </section>

    <section
      v-else-if="player.loadState.value === 'not_finished'"
      class="ms-card p-6 md:p-8 text-center"
    >
      <h2 class="text-xl font-bold mb-2">Replay Locked Until Game Ends</h2>
      <p class="ms-replay-muted mb-3">
        {{ player.errorMessage.value || 'This room is still in progress. Check back once Final Results are shown.' }}
      </p>
      <button type="button" class="ms-btn ms-btn-accent" @click="player.reload">
        <RefreshCw :size="15" aria-hidden="true" />
        <span>Check Again</span>
      </button>
    </section>

    <section
      v-else-if="player.errorMessage.value || !player.replay.value || !player.frame.value"
      class="ms-card p-6 md:p-8 text-center"
    >
      <h2 class="text-xl font-bold mb-2">Replay Unavailable</h2>
      <p class="ms-replay-muted mb-0">
        {{ player.errorMessage.value || 'This room replay could not be found.' }}
      </p>
    </section>

    <template v-else>
      <section class="ms-card p-4 md:p-5 mb-3">
        <div class="flex justify-between items-center flex-wrap gap-2 mb-3">
          <div class="flex items-center gap-2">
            <button
              type="button"
              class="ms-btn ms-btn-accent px-3"
              aria-label="Toggle replay playback"
              @click="player.togglePlay"
            >
              <Pause v-if="player.isPlaying.value" :size="16" aria-hidden="true" />
              <Play v-else :size="16" aria-hidden="true" />
              <span>{{ player.isPlaying.value ? 'Pause' : 'Play' }}</span>
            </button>

            <div class="inline-flex items-stretch" role="group" aria-label="Playback speed">
              <button
                v-for="(mult, idx) in REPLAY_SPEED_OPTIONS"
                :key="mult"
                type="button"
                class="ms-btn ms-btn-sm"
                :class="[
                  player.speed.value === mult ? 'bg-ink text-canvas font-bold' : 'ms-btn-ghost',
                  idx > 0 ? 'rounded-l-none border-l-0' : '',
                  idx < REPLAY_SPEED_OPTIONS.length - 1 ? 'rounded-r-none' : '',
                ]"
                @click="player.setSpeed(mult)"
              >
                {{ mult }}x
              </button>
            </div>
          </div>

          <div class="font-mono text-xs ms-replay-muted">
            <span class="text-ink font-semibold">{{ formatDurationMs(player.playheadMs.value) }}</span>
            <span> / {{ formatDurationMs(player.totalDurationMs.value) }}</span>
          </div>
        </div>

        <div class="ms-replay-scrubber-wrap">
          <input
            type="range"
            class="w-full mb-1 ms-replay-range"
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

      <section class="ms-card p-4 md:p-5 mb-3">
        <div class="flex justify-between items-center flex-wrap gap-2 mb-3">
          <div class="font-semibold text-ink">
            <span>{{ activeRoundLabel }}</span>
            <span v-if="player.frame.value.isPaused" class="text-accent ml-2">&middot; Paused</span>
            <span v-else-if="player.frame.value.isRoundCompleted" class="text-success ml-2">
              &middot; Completed
            </span>
          </div>
          <span
            v-if="player.frame.value.activeRound"
            class="text-xs font-mono ms-replay-muted"
          >
            Song {{ formatDurationMs(player.frame.value.songElapsedMs) }} /
            {{ formatDurationMs(player.frame.value.activeRound.durationMs) }}
          </span>
        </div>

        <div
          v-if="player.frame.value.isRoundCompleted && player.frame.value.activeRound"
          class="ms-subcard p-3 mb-3 flex items-center gap-3"
        >
          <img
            v-if="player.frame.value.activeRound.albumArtUrl"
            :src="player.frame.value.activeRound.albumArtUrl"
            :alt="player.frame.value.activeRound.cleanTitle"
            class="ms-album-art"
          />
          <div v-else class="ms-album-placeholder">
            <Music :size="32" class="text-accent" aria-hidden="true" />
          </div>
          <div class="min-w-0">
            <div class="text-xs uppercase text-success font-semibold">Answer</div>
            <div class="text-lg font-bold mb-0 truncate">{{ player.frame.value.activeRound.cleanTitle }}</div>
            <div class="ms-replay-muted truncate">{{ player.frame.value.activeRound.artistName }}</div>
          </div>
        </div>

        <div class="flex flex-col gap-3">
          <div>
            <div class="text-xs ms-replay-muted mb-1">Title Reveal</div>
            <RevealBoard
              :mask="player.frame.value.titleMask"
              label="Replay title reveal board"
              :is-paused="player.frame.value.isPaused"
              :solved="player.frame.value.isRoundCompleted"
            />
          </div>
          <div>
            <div class="text-xs ms-replay-muted mb-1">Artist Reveal</div>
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

      <div class="grid grid-cols-1 lg:grid-cols-12 gap-3">
        <div class="lg:col-span-5">
          <section class="ms-card p-4 md:p-5 h-full">
            <div class="flex justify-between items-center mb-3">
              <h2 class="text-sm text-ink font-semibold mb-0">Timeline Feed</h2>
              <span class="text-xs font-mono ms-replay-muted">{{ player.frame.value.feed.length }}</span>
            </div>

            <p v-if="player.frame.value.feed.length === 0" class="ms-replay-muted text-xs mb-0">
              Press Play or scrub forward to watch solves and round milestones.
            </p>

            <ul v-else class="list-none p-0 m-0 divide-y divide-white/10">
              <li
                v-for="item in player.frame.value.feed"
                :key="item.sequence"
                class="bg-transparent text-ink py-2 flex justify-between items-center gap-2"
              >
                <div class="min-w-0">
                  <div class="font-semibold truncate">{{ item.headline }}</div>
                  <div class="text-xs ms-replay-muted">
                    <span class="font-mono mr-1">{{ formatDurationMs(item.replayOffsetMs) }}</span>
                    <span>&middot; {{ item.detail }}</span>
                  </div>
                </div>
                <span
                  v-if="item.badgeText"
                  class="font-mono font-semibold shrink-0"
                  :class="feedDeltaClass(item)"
                >
                  {{ item.badgeText }}
                </span>
                <span
                  v-else-if="item.kind === GameTapeEventKind.RoundStarted"
                  class="text-xs font-semibold text-info shrink-0"
                >
                  Start
                </span>
              </li>
            </ul>
          </section>
        </div>

        <div class="lg:col-span-7">
          <section class="ms-card p-4 md:p-5 h-full">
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
  color: var(--color-silver);
}

.ms-replay-scrubber-wrap {
  position: relative;
}

.ms-replay-range {
  cursor: pointer;
}

.ms-replay-segments {
  position: relative;
  height: 1.5rem;
  border-radius: 0.35rem;
  background-color: rgba(255, 255, 255, 0.05);
  border: 1px solid var(--color-border);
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
}

@media (prefers-reduced-motion: no-preference) {
  .ms-replay-seg {
    transition: opacity 120ms ease;
  }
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
  color: var(--color-silver);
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
  background-color: var(--color-gold);
}
</style>
