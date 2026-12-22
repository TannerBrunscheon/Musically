<script setup lang="ts">
import { computed, shallowRef } from 'vue';
import HostChatPanel from '@/components/host/live/HostChatPanel.vue';
import HostQueueEditorPanel from '@/components/host/queue/HostQueueEditorPanel.vue';
import HostRafflePanel from '@/components/host/live/HostRafflePanel.vue';
import HostRevealPreviewCard from '@/components/host/rules/HostRevealPreviewCard.vue';
import LeaderboardPanel from '@/components/LeaderboardPanel.vue';
import { useOptionalHostSession } from '@/composables/host/hostSessionContext';
import { useHostTransport } from '@/composables/host/useHostTransport';
import { useReplayNavigation } from '@/composables/replay/useReplayNavigation';
import {
  type HostActiveSongDto,
  type HostUpNextSongDto,
  type HostAudioStatus,
  type LiveSolveFeedEntry,
  type PlayerSummaryDto,
  type RoomChatMessageDto,
  RoomStatus,
  type RoundSummaryInfo,
} from '@/types/game';
import {
  DEFAULT_GAME_ROUNDS,
  DEFAULT_SONGS_PER_ROUND,
  DEFAULT_SUMMARY_DURATION_MS,
  formatDurationMs,
} from '@/utils/maskUtils';

const props = defineProps<{
  roomCode?: string;
  status?: RoomStatus;
  gameRoundNumber?: number;
  roundNumber?: number;
  totalRounds?: number;
  songNumber?: number;
  effectiveSongsInRound?: number;
  hasMoreSongsInRound?: boolean;
  isFinalRound?: boolean;
  timeRemainingMs?: number;
  progressPercent?: number;
  currentTitleMask?: string;
  currentArtistMask?: string;
  audioStatus?: HostAudioStatus;
  hostActiveSong?: HostActiveSongDto | null;
  hostUpNextSong?: HostUpNextSongDto | null;
  liveSolveFeed?: LiveSolveFeedEntry[];
  roundSummary?: RoundSummaryInfo | null;
  primaryBoardTitle?: string;
  secondaryBoardTitle?: string;
  primaryBoardPlayers?: PlayerSummaryDto[];
  secondaryBoardPlayers?: PlayerSummaryDto[];
  topPlayers?: PlayerSummaryDto[];
  summaryRemainingMs?: number;
  scoreboardRevealed?: boolean;
  busyAction?: boolean;
  autoAdvanceEnabled?: boolean;
  summaryDelaySeconds?: number;
  publicChatMessages?: readonly RoomChatMessageDto[];
  directChatMessages?: readonly RoomChatMessageDto[];
  mutedChatPlayerIds?: readonly string[];
  unreadPublicChatCount?: number;
  unreadDirectChatCount?: number;
  chatSending?: boolean;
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
  'send-chat-announcement': [text: string];
  'send-chat-reply': [text: string, recipientPlayerId: string, replyToMessageId: string];
  'resolve-chat-message': [messageId: string, isResolved: boolean];
  'toggle-chat-mute': [playerId: string, isMuted: boolean];
  'chat-tab-change': [tab: 'solve' | 'public' | 'direct'];
}>();

const rightPanelTab = shallowRef<'solve' | 'public' | 'direct'>('solve');

function selectRightPanelTab(tab: 'solve' | 'public' | 'direct'): void {
  rightPanelTab.value = tab;
  emit('chat-tab-change', tab);
}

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

const resolvedStatus = computed(() =>
  session ? session.live.status.value : (props.status ?? RoomStatus.Lobby),
);
const resolvedGameRoundNumber = computed(() =>
  session ? session.live.gameRoundNumber.value : (props.gameRoundNumber ?? 0),
);
const resolvedRoundNumber = computed(() =>
  session ? session.live.roundNumber.value : (props.roundNumber ?? 0),
);
const resolvedTotalRounds = computed(() =>
  session ? session.live.totalRounds.value : (props.totalRounds ?? DEFAULT_GAME_ROUNDS),
);
const resolvedSongNumber = computed(() =>
  session ? session.live.songNumber.value : (props.songNumber ?? 0),
);
const resolvedEffectiveSongsInRound = computed(() =>
  session
    ? session.live.effectiveSongsInRound.value
    : (props.effectiveSongsInRound ?? DEFAULT_SONGS_PER_ROUND),
);
const resolvedHasMoreSongsInRound = computed(() =>
  session ? session.live.hasMoreSongsInRound.value : Boolean(props.hasMoreSongsInRound),
);
const resolvedIsFinalRound = computed(() =>
  session ? session.live.isFinalRound.value : Boolean(props.isFinalRound),
);
const resolvedTimeRemainingMs = computed(() =>
  session ? session.live.timeRemainingMs.value : (props.timeRemainingMs ?? 0),
);
const resolvedProgressPercent = computed(() =>
  session ? session.live.progressPercent.value : (props.progressPercent ?? 0),
);
const resolvedTitleMask = computed(() =>
  session ? session.live.currentTitleMask.value : (props.currentTitleMask ?? ''),
);
const resolvedArtistMask = computed(() =>
  session ? session.live.currentArtistMask.value : (props.currentArtistMask ?? ''),
);
const resolvedAudioStatus = computed(() =>
  session ? session.audio.audioStatus.value : (props.audioStatus ?? 'idle'),
);
const resolvedHostActiveSong = computed(() =>
  session ? session.summary.hostActiveSong.value : (props.hostActiveSong ?? null),
);
const resolvedHostUpNextSong = computed(() =>
  session ? session.summary.hostUpNextSong.value : (props.hostUpNextSong ?? null),
);
const resolvedLiveSolveFeed = computed(() =>
  session ? session.summary.liveSolveFeed.value : (props.liveSolveFeed ?? []),
);
const resolvedRoundSummary = computed(() =>
  session ? session.scoreboards.roundSummary.value : (props.roundSummary ?? null),
);
const resolvedPrimaryBoardTitle = computed(() =>
  session ? session.scoreboards.primaryBoardTitle.value : (props.primaryBoardTitle ?? ''),
);
const resolvedSecondaryBoardTitle = computed(() =>
  session ? session.scoreboards.secondaryBoardTitle.value : (props.secondaryBoardTitle ?? ''),
);
const resolvedPrimaryBoardPlayers = computed(() =>
  session ? session.scoreboards.primaryBoardPlayers.value : (props.primaryBoardPlayers ?? []),
);
const resolvedSecondaryBoardPlayers = computed(() =>
  session ? session.scoreboards.secondaryBoardPlayers.value : (props.secondaryBoardPlayers ?? []),
);
const resolvedTopPlayers = computed(() =>
  session ? session.live.topPlayers.value : (props.topPlayers ?? []),
);
const resolvedSummaryRemainingMs = computed(() =>
  session ? session.summary.summaryRemainingMs.value : (props.summaryRemainingMs ?? 0),
);
const resolvedScoreboardRevealed = computed(() =>
  session ? session.summary.scoreboardRevealed.value : Boolean(props.scoreboardRevealed),
);
const resolvedShowJoinQrOverlay = computed(() =>
  session ? session.summary.showJoinQrOverlay.value : false,
);
const resolvedLockRoomAfterStart = computed(() =>
  session ? Boolean(session.options.roomOptions.value.pacing?.lockRoomAfterStart) : false,
);
const canToggleJoinQrOverlay = computed(
  () =>
    !resolvedLockRoomAfterStart.value &&
    (resolvedStatus.value === RoomStatus.Paused || isSummaryStage.value),
);
const resolvedBusyAction = computed(() =>
  session ? session.ui.busyAction.value : Boolean(props.busyAction),
);
const resolvedAutoAdvanceEnabled = computed(() =>
  session ? session.options.autoAdvanceEnabled.value : Boolean(props.autoAdvanceEnabled),
);
const resolvedSummaryDelaySeconds = computed(() =>
  session
    ? session.options.summaryDelaySeconds.value
    : (props.summaryDelaySeconds ?? DEFAULT_SUMMARY_DURATION_MS / 1000),
);

const isActivePlay = computed(
  () =>
    resolvedStatus.value === RoomStatus.Buffering ||
    resolvedStatus.value === RoomStatus.Playing ||
    resolvedStatus.value === RoomStatus.Paused,
);

const isSummaryStage = computed(
  () =>
    resolvedStatus.value === RoomStatus.SongSummary ||
    resolvedStatus.value === RoomStatus.RoundSummary,
);

const displayTitle = computed(
  () =>
    resolvedHostActiveSong.value?.cleanTitle ??
    resolvedRoundSummary.value?.title ??
    'Loading track...',
);

const displayArtist = computed(
  () => resolvedHostActiveSong.value?.artistName ?? resolvedRoundSummary.value?.artist ?? '',
);

function formatArtistWithYear(artist: string, releaseYear?: number | null): string {
  if (!releaseYear) {
    return artist;
  }
  return artist ? `${artist} · ${releaseYear}` : String(releaseYear);
}

const displayArtistWithYear = computed(() =>
  formatArtistWithYear(displayArtist.value, resolvedHostActiveSong.value?.releaseYear),
);

const upNextArtistWithYear = computed(() => {
  const next = resolvedHostUpNextSong.value;
  return next ? formatArtistWithYear(next.artistName, next.releaseYear) : '';
});

const isRoundSummaryStage = computed(() => resolvedStatus.value === RoomStatus.RoundSummary);

const isInlineNextRoundQueueVisible = computed(
  () => isRoundSummaryStage.value && !resolvedIsFinalRound.value && Boolean(session),
);

const inlineNextRoundNumber = computed(
  () => (resolvedGameRoundNumber.value || resolvedRoundNumber.value) + 1,
);

const displayAlbumArtUrl = computed(
  () =>
    resolvedHostActiveSong.value?.albumArtUrl ?? resolvedRoundSummary.value?.albumArtUrl ?? null,
);

const { replayHref, openReplay } = useReplayNavigation(() =>
  session ? session.roomCode.value : props.roomCode,
);

function dispatchAction(
  sessionAction: (() => void | Promise<void>) | undefined,
  fallbackEmit: () => void,
): void {
  if (sessionAction) {
    void sessionAction();
    return;
  }
  fallbackEmit();
}
</script>

<template>
  <div class="row g-3">
    <!-- Left Column: Private Live Song Monitor & Transport Controls -->
    <div class="col-12 col-lg-7 d-flex flex-column gap-3">
      <section
        v-if="resolvedStatus !== RoomStatus.Finished"
        class="ms-card p-4"
        :class="isRoundSummaryStage ? 'border-warning' : ''"
        :data-testid="
          isRoundSummaryStage
            ? 'host-round-summary-banner'
            : resolvedStatus === RoomStatus.SongSummary
              ? 'host-song-summary-banner'
              : 'host-active-song-card'
        "
      >
        <div class="d-flex justify-content-between align-items-center mb-3 gap-2 flex-wrap">
          <div class="d-flex align-items-center gap-2">
            <span
              class="small text-uppercase fw-semibold"
              :class="isRoundSummaryStage ? 'text-warning' : 'text-secondary'"
            >
              {{
                isRoundSummaryStage
                  ? resolvedIsFinalRound
                    ? 'Final Round Complete'
                    : `Round ${resolvedGameRoundNumber || resolvedRoundNumber || 1} Complete`
                  : resolvedStatus === RoomStatus.SongSummary
                    ? 'Song Summary'
                    : 'Now Playing'
              }}
            </span>
          </div>
          <span v-if="isActivePlay" class="fw-bold font-monospace">
            {{ formatDurationMs(resolvedTimeRemainingMs) }} left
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
              Round {{ resolvedGameRoundNumber || resolvedRoundNumber || 1 }} of
              {{ resolvedTotalRounds }} &middot; Song {{ resolvedSongNumber || 1 }} of
              {{ resolvedEffectiveSongsInRound }}
            </div>
            <h2 class="h4 fw-bold mb-1 text-truncate">{{ displayTitle }}</h2>
            <div class="text-secondary text-truncate" data-testid="host-active-artist">
              {{ displayArtistWithYear }}
            </div>
          </div>
        </div>

        <template v-if="isActivePlay">
          <div class="progress bg-dark mb-3" style="height: 0.5rem">
            <div
              class="progress-bar"
              :class="resolvedStatus === RoomStatus.Paused ? 'bg-warning' : 'bg-info'"
              role="progressbar"
              :style="{ width: `${resolvedProgressPercent}%` }"
              :aria-valuenow="resolvedProgressPercent"
              aria-valuemin="0"
              aria-valuemax="100"
            ></div>
          </div>

          <HostRevealPreviewCard
            :current-title-mask="resolvedTitleMask"
            :current-artist-mask="resolvedArtistMask"
            :clean-title="resolvedHostActiveSong?.cleanTitle"
            :artist-name="resolvedHostActiveSong?.artistName"
          />

          <div class="d-flex flex-wrap gap-2">
            <button
              v-if="resolvedStatus === RoomStatus.Playing"
              type="button"
              class="btn btn-warning fw-semibold text-dark"
              :disabled="resolvedBusyAction"
              @click="dispatchAction(sessionTransport?.handlePausePlayback, () => emit('pause-playback'))"
            >
              <i class="bi bi-pause-fill me-1"></i>Pause
            </button>
            <button
              v-else
              type="button"
              class="btn btn-success fw-semibold"
              :disabled="resolvedBusyAction"
              @click="dispatchAction(sessionTransport?.handleResumeAudioClick, () => emit('resume-audio'))"
            >
              <i class="bi bi-play-fill me-1"></i>Resume Audio
            </button>
            <button
              type="button"
              class="btn ms-btn-ghost"
              :disabled="resolvedBusyAction"
              @click="dispatchAction(sessionTransport?.handleSkipCurrentSong, () => emit('skip-song'))"
            >
              Skip Song
            </button>
            <button
              v-if="resolvedStatus === RoomStatus.Paused"
              type="button"
              class="btn fw-semibold"
              :class="resolvedShowJoinQrOverlay ? 'btn-info text-dark' : 'ms-btn-ghost'"
              :disabled="resolvedBusyAction || !canToggleJoinQrOverlay"
              data-testid="toggle-join-qr-btn"
              @click="session?.summary.toggleJoinQrOverlay()"
            >
              <i class="bi bi-qr-code me-1"></i
              >{{ resolvedShowJoinQrOverlay ? 'Hide Join QR' : 'Show Join QR' }}
            </button>
          </div>
        </template>

        <template v-else-if="isSummaryStage">
          <div class="d-flex flex-wrap gap-2 mb-3">
            <button
              v-if="resolvedHasMoreSongsInRound"
              type="button"
              class="btn btn-warning fw-bold text-dark"
              :disabled="resolvedBusyAction"
              @click="dispatchAction(sessionTransport?.handleNextSong, () => emit('next-song'))"
            >
              <span v-if="resolvedBusyAction" class="spinner-border spinner-border-sm me-2"></span>
              <i v-else class="bi bi-skip-forward-fill me-1"></i
              >{{ `Next Song (${resolvedSongNumber + 1} / ${resolvedEffectiveSongsInRound})` }}
            </button>
            <button
              v-else-if="!resolvedIsFinalRound"
              type="button"
              class="btn btn-warning fw-bold text-dark"
              :disabled="resolvedBusyAction"
              @click="dispatchAction(sessionTransport?.handleNextRound, () => emit('next-round'))"
            >
              <span v-if="resolvedBusyAction" class="spinner-border spinner-border-sm me-2"></span>
              <i v-else class="bi bi-skip-forward-fill me-1"></i
              >{{
                `Next Round (${(resolvedGameRoundNumber || resolvedRoundNumber) + 1} / ${resolvedTotalRounds})`
              }}
            </button>
            <button
              type="button"
              class="btn fw-semibold"
              :class="resolvedIsFinalRound ? 'btn-warning text-dark' : 'ms-btn-ghost'"
              :disabled="resolvedBusyAction"
              data-testid="host-finish-or-standings-btn"
              @click="dispatchAction(sessionTransport?.handleFinishGame, () => emit('finish-game'))"
            >
              {{ resolvedIsFinalRound ? 'Show Final Standings' : 'Finish Game' }}
            </button>
            <button
              type="button"
              class="btn ms-btn-ghost fw-semibold"
              :disabled="resolvedBusyAction || resolvedScoreboardRevealed"
              @click="dispatchAction(session?.summary.revealScoreboard, () => emit('reveal-scoreboard'))"
            >
              <i class="bi bi-eye-fill me-1"></i
              >{{ resolvedScoreboardRevealed ? 'Board Revealed' : 'Reveal All' }}
            </button>
            <button
              type="button"
              class="btn fw-semibold"
              :class="resolvedShowJoinQrOverlay ? 'btn-info text-dark' : 'ms-btn-ghost'"
              :disabled="resolvedBusyAction || !canToggleJoinQrOverlay"
              data-testid="toggle-join-qr-btn"
              @click="session?.summary.toggleJoinQrOverlay()"
            >
              <i class="bi bi-qr-code me-1"></i
              >{{ resolvedShowJoinQrOverlay ? 'Hide Join QR' : 'Show Join QR' }}
            </button>
          </div>
        </template>

        <!-- Read-only Pacing & Audio Status (editable in Settings) -->
        <div class="ms-subcard px-3 py-2 mt-3 d-flex justify-content-between align-items-center flex-wrap gap-2 small">
          <div class="text-secondary">
            <template v-if="resolvedAutoAdvanceEnabled">
              <i class="bi bi-hourglass-split text-info me-1"></i>
              <template v-if="isSummaryStage && resolvedScoreboardRevealed">
                <span class="text-info">
                  Board revealed &mdash; advancing in
                  {{ Math.ceil(resolvedSummaryRemainingMs / 1000) }}s...
                </span>
              </template>
              <template v-else-if="isSummaryStage">
                <span class="text-info">
                  Waiting for Stage leaderboard reveal (holds {{ resolvedSummaryDelaySeconds }}s
                  once revealed)...
                </span>
              </template>
              <template v-else>
                Auto-Advance on ({{ resolvedSummaryDelaySeconds }}s hold)
              </template>
            </template>
            <template v-else>
              <i class="bi bi-hand-index me-1"></i>Auto-Advance off &mdash; advance manually
            </template>
          </div>
          <span class="text-secondary">
            <i class="bi bi-broadcast me-1"></i>Audio: {{ resolvedAudioStatus }}
          </span>
        </div>
      </section>

      <!-- Host-Only Up Next Preview (visible during SongSummary / RoundSummary) -->
      <section
        v-if="isSummaryStage"
        class="ms-card p-4"
        data-testid="host-up-next-card"
      >
        <div class="d-flex justify-content-between align-items-center mb-2 gap-2 flex-wrap">
          <span class="small text-uppercase text-info fw-semibold">
            <i class="bi bi-skip-end-fill me-1"></i>Up Next
          </span>
          <span v-if="resolvedHostUpNextSong" class="small text-secondary font-monospace">
            {{
              resolvedHostUpNextSong.isNextRound
                ? `Next Round ${resolvedHostUpNextSong.gameRoundNumber} · Song ${resolvedHostUpNextSong.songNumber}`
                : `Round ${resolvedHostUpNextSong.gameRoundNumber} · Song ${resolvedHostUpNextSong.songNumber}`
            }}
          </span>
        </div>

        <div
          v-if="resolvedHostUpNextSong"
          class="d-flex align-items-center gap-3"
        >
          <img
            v-if="resolvedHostUpNextSong.albumArtUrl"
            :src="resolvedHostUpNextSong.albumArtUrl"
            :alt="resolvedHostUpNextSong.cleanTitle"
            class="ms-album-art"
          />
          <div v-else class="ms-album-placeholder">
            <i class="bi bi-music-note-list fs-2 text-info"></i>
          </div>
          <div class="min-w-0 flex-grow-1">
            <div class="h5 fw-bold mb-1 text-truncate">
              {{ resolvedHostUpNextSong.cleanTitle }}
            </div>
            <div class="text-secondary text-truncate" data-testid="host-up-next-artist">
              {{ upNextArtistWithYear }}
            </div>
          </div>
        </div>
        <div
          v-else-if="resolvedIsFinalRound"
          class="text-warning fw-semibold small py-2"
          data-testid="host-final-round-complete-notice"
        >
          <i class="bi bi-trophy-fill me-2"></i>Final Round Complete &mdash; Next Shows Final Standings
        </div>
        <div v-else class="text-secondary small py-2">
          Next track will be selected when advancing.
        </div>
      </section>

      <!-- Inline Next-Round Queue Controls during non-final RoundSummary -->
      <section
        v-if="isInlineNextRoundQueueVisible"
        class="ms-card p-4"
        data-testid="host-inline-next-round-queue"
      >
        <div class="d-flex justify-content-between align-items-center mb-3 gap-2 flex-wrap">
          <h3 class="h6 fw-bold mb-0">
            <i class="bi bi-list-ol me-2 text-warning"></i>Next Round Queue (Round
            {{ inlineNextRoundNumber }})
          </h3>
          <span class="small text-secondary">Adjust songs before starting Round {{ inlineNextRoundNumber }}</span>
        </div>
        <HostQueueEditorPanel :only-game-round-number="inlineNextRoundNumber" />
      </section>

      <!-- Finished Header Card -->
      <section v-if="resolvedStatus === RoomStatus.Finished" class="ms-card border-warning p-4">
        <div class="d-flex justify-content-between align-items-center flex-wrap gap-3">
          <div>
            <div class="small text-uppercase text-warning fw-semibold mb-1">
              Game Ended
            </div>
            <h2 class="h4 fw-bold mb-0">
              Final Standings ({{ resolvedTotalRounds }} Round{{
                resolvedTotalRounds === 1 ? '' : 's'
              }})
            </h2>
          </div>
          <div class="d-flex flex-wrap gap-2">
            <button
              type="button"
              class="btn ms-btn-ghost fw-semibold"
              :disabled="resolvedBusyAction || resolvedScoreboardRevealed"
              @click="dispatchAction(session?.summary.revealScoreboard, () => emit('reveal-scoreboard'))"
            >
              <i class="bi bi-eye-fill me-1"></i
              >{{ resolvedScoreboardRevealed ? 'Board Revealed' : 'Reveal All' }}
            </button>
            <a
              v-if="replayHref"
              :href="replayHref"
              class="btn ms-btn-ghost fw-semibold"
              @click.prevent="openReplay"
            >
              <i class="bi bi-film me-1"></i>Watch Replay
            </a>
            <button
              type="button"
              class="btn btn-warning fw-bold text-dark px-4"
              @click="dispatchAction(session?.ui.playAgain, () => emit('play-again'))"
            >
              Play Again
            </button>
          </div>
        </div>
      </section>

      <!-- Host Drink Raffle Draw & Ticket Ledger (summaries / finished) -->
      <HostRafflePanel />

      <!-- Compact Standings Overview on Summary / Finished (Finished shows Overall only) -->
      <section v-if="isSummaryStage" class="ms-card p-4">
        <div class="row g-3">
          <div class="col-12 col-md-6">
            <LeaderboardPanel
              :players="resolvedPrimaryBoardPlayers"
              :title="resolvedPrimaryBoardTitle"
              :max-entries="Math.max(15, resolvedPrimaryBoardPlayers.length)"
              show-last-song-points
            />
          </div>
          <div class="col-12 col-md-6">
            <LeaderboardPanel
              :players="resolvedSecondaryBoardPlayers"
              :title="resolvedSecondaryBoardTitle"
              :max-entries="Math.max(15, resolvedSecondaryBoardPlayers.length)"
              show-last-song-points
            />
          </div>
        </div>
      </section>
      <section v-else-if="resolvedStatus === RoomStatus.Finished" class="ms-card p-4">
        <LeaderboardPanel
          :players="resolvedSecondaryBoardPlayers"
          :title="resolvedSecondaryBoardTitle"
          :max-entries="Math.max(15, resolvedSecondaryBoardPlayers.length)"
          show-last-song-points
        />
      </section>
    </div>

    <!-- Right Column: Live Solve Feed / Room Chat / Direct Inbox & Quick Standings -->
    <div class="col-12 col-lg-5 d-flex flex-column gap-3">
      <section class="ms-card p-3 p-md-4">
        <div class="d-flex justify-content-between align-items-center mb-3 gap-2 flex-wrap">
          <div class="btn-group btn-group-sm" role="tablist" aria-label="Live Console Feed Tabs">
            <button
              type="button"
              role="tab"
              class="btn"
              :class="rightPanelTab === 'solve' ? 'btn-warning text-dark fw-semibold' : 'ms-btn-ghost'"
              :aria-selected="rightPanelTab === 'solve'"
              data-testid="host-feed-tab-solve"
              @click="selectRightPanelTab('solve')"
            >
              Solve Feed
              <span class="ms-1 font-monospace small">({{ resolvedLiveSolveFeed.length }})</span>
            </button>
            <button
              type="button"
              role="tab"
              class="btn"
              :class="rightPanelTab === 'public' ? 'btn-warning text-dark fw-semibold' : 'ms-btn-ghost'"
              :aria-selected="rightPanelTab === 'public'"
              data-testid="host-feed-tab-public-chat"
              @click="selectRightPanelTab('public')"
            >
              Room Chat
              <span
                v-if="(props.unreadPublicChatCount ?? 0) > 0"
                class="badge text-bg-danger ms-1"
                data-testid="host-unread-public-chat"
              >
                {{ props.unreadPublicChatCount }}
              </span>
            </button>
            <button
              type="button"
              role="tab"
              class="btn"
              :class="rightPanelTab === 'direct' ? 'btn-info text-dark fw-semibold' : 'ms-btn-ghost'"
              :aria-selected="rightPanelTab === 'direct'"
              data-testid="host-feed-tab-direct-inbox"
              @click="selectRightPanelTab('direct')"
            >
              Inbox
              <span
                v-if="(props.unreadDirectChatCount ?? 0) > 0"
                class="badge text-bg-danger ms-1"
                data-testid="host-unread-direct-inbox"
              >
                {{ props.unreadDirectChatCount }}
              </span>
            </button>
          </div>
        </div>

        <template v-if="rightPanelTab === 'solve'">
          <p v-if="resolvedLiveSolveFeed.length === 0" class="text-secondary small mb-0">
            Correct Title &amp; Artist solves appear here in real time.
          </p>

          <ul v-else class="list-group list-group-flush ms-solve-feed">
            <li
              v-for="entry in resolvedLiveSolveFeed"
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
        </template>

        <HostChatPanel
          v-else-if="rightPanelTab === 'public'"
          mode="public"
          :messages="props.publicChatMessages ?? []"
          :muted-player-ids="props.mutedChatPlayerIds ?? []"
          :sending="Boolean(props.chatSending)"
          @send-announcement="emit('send-chat-announcement', $event)"
          @toggle-mute="(playerId, isMuted) => emit('toggle-chat-mute', playerId, isMuted)"
        />

        <HostChatPanel
          v-else
          mode="direct"
          :messages="props.directChatMessages ?? []"
          :muted-player-ids="props.mutedChatPlayerIds ?? []"
          :sending="Boolean(props.chatSending)"
          @send-reply="(text, recipientPlayerId, replyToMessageId) => emit('send-chat-reply', text, recipientPlayerId, replyToMessageId)"
          @resolve="(messageId, isResolved) => emit('resolve-chat-message', messageId, isResolved)"
          @toggle-mute="(playerId, isMuted) => emit('toggle-chat-mute', playerId, isMuted)"
        />
      </section>

      <section v-if="isActivePlay" class="ms-card p-4">
        <LeaderboardPanel
          :players="resolvedTopPlayers"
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
