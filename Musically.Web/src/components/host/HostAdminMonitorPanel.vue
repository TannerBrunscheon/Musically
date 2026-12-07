<script setup lang="ts">
import { computed } from 'vue';
import LeaderboardPanel from '@/components/LeaderboardPanel.vue';
import {
  type HostActiveSongDto,
  type HostAudioStatus,
  type LiveSolveFeedEntry,
  type PlayerSummaryDto,
  RoomStatus,
  type RoundSummaryInfo,
} from '@/types/game';
import {
  buildHostRevealRow,
  formatDurationMs,
  MAX_SUMMARY_DURATION_MS,
  MIN_SUMMARY_DURATION_MS,
} from '@/utils/maskUtils';

const props = defineProps<{
  status: RoomStatus;
  gameRoundNumber: number;
  roundNumber: number;
  totalRounds: number;
  songNumber: number;
  effectiveSongsInRound: number;
  hasMoreSongsInRound: boolean;
  isFinalRound: boolean;
  timeRemainingMs: number;
  progressPercent: number;
  currentTitleMask: string;
  currentArtistMask: string;
  audioStatus: HostAudioStatus;
  hostActiveSong: HostActiveSongDto | null;
  liveSolveFeed: LiveSolveFeedEntry[];
  roundSummary: RoundSummaryInfo | null;
  primaryBoardTitle: string;
  secondaryBoardTitle: string;
  primaryBoardPlayers: PlayerSummaryDto[];
  secondaryBoardPlayers: PlayerSummaryDto[];
  topPlayers: PlayerSummaryDto[];
  summaryRemainingMs: number;
  scoreboardRevealed?: boolean;
  busyAction: boolean;
}>();

const emit = defineEmits<{
  'pause-playback': [];
  'resume-audio': [];
  'skip-song': [];
  'next-song': [];
  'next-round': [];
  'finish-game': [];
  'reveal-scoreboard': [];
  'play-again': [];
  'auto-advance-change': [];
}>();

const autoAdvanceEnabled = defineModel<boolean>('autoAdvanceEnabled', { required: true });
const summaryDelaySeconds = defineModel<number>('summaryDelaySeconds', { required: true });

const isActivePlay = computed(
  () =>
    props.status === RoomStatus.Buffering ||
    props.status === RoomStatus.Playing ||
    props.status === RoomStatus.Paused,
);

const isSummaryStage = computed(
  () => props.status === RoomStatus.SongSummary || props.status === RoomStatus.RoundSummary,
);

const displayTitle = computed(
  () => props.hostActiveSong?.cleanTitle ?? props.roundSummary?.title ?? 'Loading track...',
);

const displayArtist = computed(
  () => props.hostActiveSong?.artistName ?? props.roundSummary?.artist ?? '',
);

const displayAlbumArtUrl = computed(
  () => props.hostActiveSong?.albumArtUrl ?? props.roundSummary?.albumArtUrl ?? null,
);

const titleReveal = computed(() =>
  buildHostRevealRow(props.currentTitleMask, props.hostActiveSong?.cleanTitle),
);

const artistReveal = computed(() =>
  buildHostRevealRow(props.currentArtistMask, props.hostActiveSong?.artistName),
);
</script>

<template>
  <div class="row g-3">
    <!-- Left Column: Private Live Song Monitor & Transport Controls -->
    <div class="col-12 col-lg-7 d-flex flex-column gap-3">
      <section v-if="status !== RoomStatus.Finished" class="ms-card p-4">
        <div class="d-flex justify-content-between align-items-center mb-3 gap-2 flex-wrap">
          <span class="small text-secondary fw-semibold">Now Playing</span>
          <span v-if="isActivePlay" class="fw-bold font-monospace">
            {{ formatDurationMs(timeRemainingMs) }} left
          </span>
          <span v-else class="small text-secondary">
            {{ status === RoomStatus.SongSummary ? 'Song Summary' : 'Round Summary' }}
          </span>
        </div>

        <div class="d-flex align-items-center gap-3 mb-3">
          <img
            v-if="displayAlbumArtUrl"
            :src="displayAlbumArtUrl"
            :alt="displayTitle"
            class="ms-album-art"
          />
          <div v-else class="ms-album-placeholder">
            <i class="bi bi-music-note-beamed fs-2 text-warning"></i>
          </div>
          <div class="min-w-0 flex-grow-1">
            <div class="small text-secondary mb-1">
              Round {{ gameRoundNumber || roundNumber || 1 }} of {{ totalRounds }} &middot; Song
              {{ songNumber || 1 }} of {{ effectiveSongsInRound }}
            </div>
            <h2 class="h4 fw-bold mb-1 text-truncate">{{ displayTitle }}</h2>
            <div class="text-secondary text-truncate">{{ displayArtist }}</div>
          </div>
        </div>

        <template v-if="isActivePlay">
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

          <div class="ms-subcard p-3 mb-3">
            <div class="d-flex justify-content-between align-items-center flex-wrap gap-2 mb-3">
              <span class="small text-secondary fw-semibold">Visible on Stage &amp; Player Screens</span>
              <span class="small text-secondary d-inline-flex align-items-center gap-3">
                <span class="d-inline-flex align-items-center gap-1">
                  <span class="ms-host-hint-swatch ms-host-hint-swatch--revealed"></span>
                  <span>Shown</span>
                </span>
                <span class="d-inline-flex align-items-center gap-1">
                  <span class="ms-host-hint-swatch ms-host-hint-swatch--hidden"></span>
                  <span>Hidden</span>
                </span>
              </span>
            </div>

            <div class="d-flex flex-column gap-3">
              <div>
                <div class="d-flex justify-content-between align-items-center mb-1">
                  <span class="small text-secondary">Title</span>
                  <span
                    v-if="titleReveal.totalLetters > 0"
                    class="small text-secondary font-monospace"
                  >
                    {{ titleReveal.revealedLetters }}/{{ titleReveal.totalLetters }}
                  </span>
                </div>
                <div
                  v-if="titleReveal.words.length > 0"
                  class="ms-host-hint-words"
                  role="region"
                  aria-label="Host preview of visible title letters"
                >
                  <div
                    v-for="(word, wordIdx) in titleReveal.words"
                    :key="`t-${wordIdx}-${word.length}`"
                    class="ms-host-hint-word"
                  >
                    <span
                      v-for="(slot, slotIdx) in word"
                      :key="`t-${wordIdx}-${slotIdx}`"
                      class="ms-host-hint-tile"
                      :class="`ms-host-hint-tile--${slot.state}`"
                    >
                      {{ slot.char }}
                    </span>
                  </div>
                </div>
                <div v-else class="small text-secondary">Preparing reveal board...</div>
              </div>

              <div>
                <div class="d-flex justify-content-between align-items-center mb-1">
                  <span class="small text-secondary">Artist</span>
                  <span
                    v-if="artistReveal.totalLetters > 0"
                    class="small text-secondary font-monospace"
                  >
                    {{ artistReveal.revealedLetters }}/{{ artistReveal.totalLetters }}
                  </span>
                </div>
                <div
                  v-if="artistReveal.words.length > 0"
                  class="ms-host-hint-words"
                  role="region"
                  aria-label="Host preview of visible artist letters"
                >
                  <div
                    v-for="(word, wordIdx) in artistReveal.words"
                    :key="`a-${wordIdx}-${word.length}`"
                    class="ms-host-hint-word"
                  >
                    <span
                      v-for="(slot, slotIdx) in word"
                      :key="`a-${wordIdx}-${slotIdx}`"
                      class="ms-host-hint-tile"
                      :class="`ms-host-hint-tile--${slot.state}`"
                    >
                      {{ slot.char }}
                    </span>
                  </div>
                </div>
                <div v-else class="small text-secondary">Preparing reveal board...</div>
              </div>
            </div>
          </div>

          <div class="d-flex flex-wrap gap-2">
            <button
              v-if="status === RoomStatus.Playing"
              type="button"
              class="btn btn-warning fw-semibold text-dark"
              :disabled="busyAction"
              @click="emit('pause-playback')"
            >
              <i class="bi bi-pause-fill me-1"></i>Pause
            </button>
            <button
              v-else
              type="button"
              class="btn btn-success fw-semibold"
              :disabled="busyAction"
              @click="emit('resume-audio')"
            >
              <i class="bi bi-play-fill me-1"></i>Resume Audio
            </button>
            <button
              type="button"
              class="btn ms-btn-ghost"
              :disabled="busyAction"
              @click="emit('skip-song')"
            >
              Skip Song
            </button>
          </div>
        </template>

        <template v-else-if="isSummaryStage">
          <div class="d-flex flex-wrap gap-2 mb-3">
            <button
              v-if="hasMoreSongsInRound"
              type="button"
              class="btn btn-warning fw-bold text-dark"
              :disabled="busyAction"
              @click="emit('next-song')"
            >
              <span v-if="busyAction" class="spinner-border spinner-border-sm me-2"></span>
              <i v-else class="bi bi-skip-forward-fill me-1"></i>Next Song ({{ songNumber + 1 }} /
              {{ effectiveSongsInRound }})
            </button>
            <button
              v-else-if="!isFinalRound"
              type="button"
              class="btn btn-warning fw-bold text-dark"
              :disabled="busyAction"
              @click="emit('next-round')"
            >
              <span v-if="busyAction" class="spinner-border spinner-border-sm me-2"></span>
              <i v-else class="bi bi-skip-forward-fill me-1"></i>Next Round ({{
                (gameRoundNumber || roundNumber) + 1
              }}
              / {{ totalRounds }})
            </button>
            <button
              type="button"
              class="btn fw-semibold"
              :class="isFinalRound ? 'btn-warning text-dark' : 'ms-btn-ghost'"
              :disabled="busyAction"
              @click="emit('finish-game')"
            >
              Finish Game
            </button>
            <button
              type="button"
              class="btn ms-btn-ghost fw-semibold"
              :disabled="busyAction || scoreboardRevealed"
              @click="emit('reveal-scoreboard')"
            >
              <i class="bi bi-eye-fill me-1"></i
              >{{ scoreboardRevealed ? 'Board Revealed' : 'Reveal All' }}
            </button>
          </div>
        </template>

        <!-- Existing Round Options (Auto-Advance & Summary Delay) -->
        <div class="ms-subcard p-3 mt-3">
          <div class="d-flex justify-content-between align-items-center flex-wrap gap-2">
            <div class="form-check form-switch mb-0">
              <input
                id="adminAutoAdvance"
                v-model="autoAdvanceEnabled"
                class="form-check-input"
                type="checkbox"
                role="switch"
                @change="emit('auto-advance-change')"
              />
              <label class="form-check-label fw-semibold" for="adminAutoAdvance">
                Auto-Advance Summary
              </label>
            </div>
            <span class="small text-secondary">
              <i class="bi bi-broadcast me-1"></i>Audio: {{ audioStatus }}
            </span>
          </div>
          <div v-if="autoAdvanceEnabled" class="mt-2">
            <label class="small text-secondary d-flex justify-content-between mb-1">
              <span>Summary Hold Duration</span>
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
            <div v-if="isSummaryStage" class="small text-info">
              <i class="bi bi-hourglass-split me-1"></i>
              <template v-if="scoreboardRevealed">
                Board revealed &mdash; advancing in {{ Math.ceil(summaryRemainingMs / 1000) }}s...
              </template>
              <template v-else>
                Waiting for Stage leaderboard reveal (holds {{ summaryDelaySeconds }}s once
                revealed)...
              </template>
            </div>
          </div>
        </div>
      </section>

      <!-- Finished Header Card -->
      <section v-else class="ms-card p-4">
        <div class="d-flex justify-content-between align-items-center flex-wrap gap-3">
          <div>
            <div class="small text-secondary mb-1">Game Complete</div>
            <h2 class="h4 fw-bold mb-0">
              Final Standings ({{ totalRounds }} Round{{ totalRounds === 1 ? '' : 's' }})
            </h2>
          </div>
          <div class="d-flex flex-wrap gap-2">
            <button
              type="button"
              class="btn ms-btn-ghost fw-semibold"
              :disabled="busyAction || scoreboardRevealed"
              @click="emit('reveal-scoreboard')"
            >
              <i class="bi bi-eye-fill me-1"></i
              >{{ scoreboardRevealed ? 'Board Revealed' : 'Reveal All' }}
            </button>
            <button
              type="button"
              class="btn btn-warning fw-bold text-dark px-4"
              @click="emit('play-again')"
            >
              Play Again
            </button>
          </div>
        </div>
      </section>

      <!-- Compact Standings Overview on Summary / Finished -->
      <section v-if="isSummaryStage || status === RoomStatus.Finished" class="ms-card p-4">
        <div class="row g-3">
          <div class="col-12 col-md-6">
            <LeaderboardPanel
              :players="primaryBoardPlayers"
              :title="primaryBoardTitle"
              :max-entries="Math.max(15, primaryBoardPlayers.length)"
              show-last-round-points
            />
          </div>
          <div class="col-12 col-md-6">
            <LeaderboardPanel
              :players="secondaryBoardPlayers"
              :title="secondaryBoardTitle"
              :max-entries="Math.max(15, secondaryBoardPlayers.length)"
              show-last-round-points
            />
          </div>
        </div>
      </section>
    </div>

    <!-- Right Column: Live Solve Feed & Quick Standings -->
    <div class="col-12 col-lg-5 d-flex flex-column gap-3">
      <section class="ms-card p-4">
        <div class="d-flex justify-content-between align-items-center mb-3">
          <h3 class="h6 text-secondary fw-semibold mb-0">Live Solve Feed</h3>
          <span class="small text-secondary font-monospace">{{ liveSolveFeed.length }}</span>
        </div>

        <p v-if="liveSolveFeed.length === 0" class="text-secondary small mb-0">
          Correct Title &amp; Artist solves appear here in real time.
        </p>

        <ul v-else class="list-group list-group-flush ms-solve-feed">
          <li
            v-for="entry in liveSolveFeed"
            :key="entry.id"
            class="list-group-item bg-transparent text-light border-secondary-subtle px-0 py-2 d-flex justify-content-between align-items-center gap-2"
          >
            <div class="min-w-0">
              <div class="fw-semibold text-truncate">{{ entry.displayName }}</div>
              <div class="small text-secondary">
                <span class="text-capitalize">{{ entry.target }}</span>
                <span v-if="entry.fullySolved" class="text-success"> &middot; Both solved</span>
                <span> &middot; {{ (entry.solveTimeMs / 1000).toFixed(1) }}s</span>
              </div>
            </div>
            <div class="text-end flex-shrink-0">
              <div class="fw-bold text-warning">+{{ entry.pointsAwarded }}</div>
              <div class="small text-secondary">{{ entry.totalScore }} pts</div>
            </div>
          </li>
        </ul>
      </section>

      <section v-if="isActivePlay" class="ms-card p-4">
        <LeaderboardPanel
          :players="topPlayers"
          title="Current Top Standings"
          :max-entries="10"
          empty-text="No players have scored yet."
        />
      </section>
    </div>
  </div>
</template>

<style scoped>
.ms-solve-feed {
  max-height: 22rem;
  overflow-y: auto;
}
</style>
