<script setup lang="ts">
import {
  Eye,
  Film,
  Hand,
  Hourglass,
  ListOrdered,
  Music,
  Pause,
  Play,
  QrCode,
  Radio,
  SkipForward,
  Trophy,
} from '@lucide/vue';
import { computed, shallowRef } from 'vue';
import HostLiveFeedPanel from '@/components/host/live/HostLiveFeedPanel.vue';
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
  <div class="grid grid-cols-1 lg:grid-cols-12 gap-3">
    <!-- Left Column: Private Live Song Monitor & Transport Controls -->
    <div class="lg:col-span-7 flex flex-col gap-3">
      <section
        v-if="resolvedStatus !== RoomStatus.Finished"
        class="ms-card p-4"
        :class="isRoundSummaryStage ? 'border-accent' : ''"
        :data-testid="
          isRoundSummaryStage
            ? 'host-round-summary-banner'
            : resolvedStatus === RoomStatus.SongSummary
              ? 'host-song-summary-banner'
              : 'host-active-song-card'
        "
      >
        <div class="flex justify-between items-center mb-3 gap-2 flex-wrap">
          <div class="flex items-center gap-2">
            <span
              class="text-xs uppercase font-semibold"
              :class="isRoundSummaryStage ? 'text-accent' : 'text-ink-muted'"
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
          <span v-if="isActivePlay" class="font-bold font-mono">
            {{ formatDurationMs(resolvedTimeRemainingMs) }} left
          </span>
        </div>

        <div class="flex items-center gap-3 mb-3">
          <img
            v-if="displayAlbumArtUrl"
            :src="displayAlbumArtUrl"
            :alt="displayTitle"
            class="ms-album-art"
          />
          <div v-else class="ms-album-placeholder">
            <Music :size="28" class="text-accent" aria-hidden="true" />
          </div>
          <div class="min-w-0 flex-1">
            <div class="text-xs text-ink-muted mb-1">
              Round {{ resolvedGameRoundNumber || resolvedRoundNumber || 1 }} of
              {{ resolvedTotalRounds }} &middot; Song {{ resolvedSongNumber || 1 }} of
              {{ resolvedEffectiveSongsInRound }}
            </div>
            <h2 class="text-xl font-bold mb-1">{{ displayTitle }}</h2>
            <div class="text-ink-muted" data-testid="host-active-artist">
              {{ displayArtistWithYear }}
            </div>
          </div>
        </div>

        <template v-if="isActivePlay">
          <progress
            class="ms-song-progress mb-3"
            :class="{ 'ms-song-progress--paused': resolvedStatus === RoomStatus.Paused }"
            :value="resolvedProgressPercent"
            max="100"
            aria-label="Song progress"
          ></progress>

          <HostRevealPreviewCard
            :current-title-mask="resolvedTitleMask"
            :current-artist-mask="resolvedArtistMask"
            :clean-title="resolvedHostActiveSong?.cleanTitle"
            :artist-name="resolvedHostActiveSong?.artistName"
          />

          <div class="flex flex-wrap gap-2">
            <button
              v-if="resolvedStatus === RoomStatus.Playing"
              type="button"
              class="ms-btn ms-btn-accent"
              :disabled="resolvedBusyAction"
              @click="dispatchAction(sessionTransport?.handlePausePlayback, () => emit('pause-playback'))"
            >
              <Pause :size="15" aria-hidden="true" />
              <span>Pause</span>
            </button>
            <button
              v-else
              type="button"
              class="ms-btn ms-btn-success"
              :disabled="resolvedBusyAction"
              @click="dispatchAction(sessionTransport?.handleResumeAudioClick, () => emit('resume-audio'))"
            >
              <Play :size="15" aria-hidden="true" />
              <span>Resume Audio</span>
            </button>
            <button
              type="button"
              class="ms-btn ms-btn-ghost"
              :disabled="resolvedBusyAction"
              @click="dispatchAction(sessionTransport?.handleSkipCurrentSong, () => emit('skip-song'))"
            >
              Skip Song
            </button>
            <button
              v-if="resolvedStatus === RoomStatus.Paused"
              type="button"
              class="ms-btn"
              :class="resolvedShowJoinQrOverlay ? 'ms-btn-info' : 'ms-btn-ghost'"
              :disabled="resolvedBusyAction || !canToggleJoinQrOverlay"
              data-testid="toggle-join-qr-btn"
              @click="session?.summary.toggleJoinQrOverlay()"
            >
              <QrCode :size="15" aria-hidden="true" />
              <span>{{ resolvedShowJoinQrOverlay ? 'Hide Join QR' : 'Show Join QR' }}</span>
            </button>
          </div>
        </template>

        <template v-else-if="isSummaryStage">
          <div class="flex flex-wrap gap-2 mb-3">
            <button
              v-if="resolvedHasMoreSongsInRound"
              type="button"
              class="ms-btn ms-btn-accent"
              :disabled="resolvedBusyAction"
              @click="dispatchAction(sessionTransport?.handleNextSong, () => emit('next-song'))"
            >
              <span v-if="resolvedBusyAction" class="ms-spinner w-4 h-4"></span>
              <SkipForward v-else :size="15" aria-hidden="true" />
              <span>{{ `Next Song (${resolvedSongNumber + 1} / ${resolvedEffectiveSongsInRound})` }}</span>
            </button>
            <button
              v-else-if="!resolvedIsFinalRound"
              type="button"
              class="ms-btn ms-btn-accent"
              :disabled="resolvedBusyAction"
              @click="dispatchAction(sessionTransport?.handleNextRound, () => emit('next-round'))"
            >
              <span v-if="resolvedBusyAction" class="ms-spinner w-4 h-4"></span>
              <SkipForward v-else :size="15" aria-hidden="true" />
              <span>{{
                `Next Round (${(resolvedGameRoundNumber || resolvedRoundNumber) + 1} / ${resolvedTotalRounds})`
              }}</span>
            </button>
            <button
              type="button"
              class="ms-btn"
              :class="resolvedIsFinalRound ? 'ms-btn-accent' : 'ms-btn-ghost'"
              :disabled="resolvedBusyAction"
              data-testid="host-finish-or-standings-btn"
              @click="dispatchAction(sessionTransport?.handleFinishGame, () => emit('finish-game'))"
            >
              {{ resolvedIsFinalRound ? 'Show Final Standings' : 'Finish Game' }}
            </button>
            <button
              type="button"
              class="ms-btn ms-btn-ghost"
              :disabled="resolvedBusyAction || resolvedScoreboardRevealed"
              @click="dispatchAction(session?.summary.revealScoreboard, () => emit('reveal-scoreboard'))"
            >
              <Eye :size="15" aria-hidden="true" />
              <span>{{ resolvedScoreboardRevealed ? 'Board Revealed' : 'Reveal All' }}</span>
            </button>
            <button
              type="button"
              class="ms-btn"
              :class="resolvedShowJoinQrOverlay ? 'ms-btn-info' : 'ms-btn-ghost'"
              :disabled="resolvedBusyAction || !canToggleJoinQrOverlay"
              data-testid="toggle-join-qr-btn"
              @click="session?.summary.toggleJoinQrOverlay()"
            >
              <QrCode :size="15" aria-hidden="true" />
              <span>{{ resolvedShowJoinQrOverlay ? 'Hide Join QR' : 'Show Join QR' }}</span>
            </button>
          </div>
        </template>

        <!-- Read-only Pacing & Audio Status (editable in Settings) -->
        <div class="ms-subcard px-3 py-2 mt-3 flex justify-between items-center flex-wrap gap-2 text-xs">
          <div class="text-ink-muted inline-flex items-center gap-1.5">
            <template v-if="resolvedAutoAdvanceEnabled">
              <Hourglass :size="13" class="text-info shrink-0" aria-hidden="true" />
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
                <span>Auto-Advance on ({{ resolvedSummaryDelaySeconds }}s hold)</span>
              </template>
            </template>
            <template v-else>
              <Hand :size="13" class="shrink-0" aria-hidden="true" />
              <span>Auto-Advance off &mdash; advance manually</span>
            </template>
          </div>
          <span class="text-ink-muted inline-flex items-center gap-1.5">
            <Radio :size="13" aria-hidden="true" />
            <span>Audio: {{ resolvedAudioStatus }}</span>
          </span>
        </div>
      </section>

      <!-- Host-Only Up Next Preview (visible during SongSummary / RoundSummary) -->
      <section
        v-if="isSummaryStage"
        class="ms-card p-4"
        data-testid="host-up-next-card"
      >
        <div class="flex justify-between items-center mb-2 gap-2 flex-wrap">
          <span class="text-xs uppercase text-info font-semibold inline-flex items-center gap-1">
            <SkipForward :size="13" aria-hidden="true" />
            <span>Up Next</span>
          </span>
          <span v-if="resolvedHostUpNextSong" class="text-xs text-ink-muted font-mono">
            {{
              resolvedHostUpNextSong.isNextRound
                ? `Next Round ${resolvedHostUpNextSong.gameRoundNumber} · Song ${resolvedHostUpNextSong.songNumber}`
                : `Round ${resolvedHostUpNextSong.gameRoundNumber} · Song ${resolvedHostUpNextSong.songNumber}`
            }}
          </span>
        </div>

        <div
          v-if="resolvedHostUpNextSong"
          class="flex items-center gap-3"
        >
          <img
            v-if="resolvedHostUpNextSong.albumArtUrl"
            :src="resolvedHostUpNextSong.albumArtUrl"
            :alt="resolvedHostUpNextSong.cleanTitle"
            class="ms-album-art"
          />
          <div v-else class="ms-album-placeholder">
            <ListOrdered :size="28" class="text-info" aria-hidden="true" />
          </div>
          <div class="min-w-0 flex-1">
            <div class="text-lg font-bold mb-1 truncate">
              {{ resolvedHostUpNextSong.cleanTitle }}
            </div>
            <div class="text-ink-muted truncate" data-testid="host-up-next-artist">
              {{ upNextArtistWithYear }}
            </div>
          </div>
        </div>
        <div
          v-else-if="resolvedIsFinalRound"
          class="text-accent font-semibold text-xs py-2 flex items-center gap-2"
          data-testid="host-final-round-complete-notice"
        >
          <Trophy :size="15" aria-hidden="true" />
          <span>Final Round Complete &mdash; Next Shows Final Standings</span>
        </div>
        <div v-else class="text-ink-muted text-xs py-2">
          Next track will be selected when advancing.
        </div>
      </section>

      <!-- Inline Next-Round Queue Controls during non-final RoundSummary -->
      <section
        v-if="isInlineNextRoundQueueVisible"
        class="ms-card p-4"
        data-testid="host-inline-next-round-queue"
      >
        <div class="flex justify-between items-center mb-3 gap-2 flex-wrap">
          <h3 class="text-sm font-bold mb-0 inline-flex items-center gap-2">
            <ListOrdered :size="16" class="text-accent" aria-hidden="true" />
            <span>Next Round Queue (Round {{ inlineNextRoundNumber }})</span>
          </h3>
          <span class="text-xs text-ink-muted">Adjust songs before starting Round {{ inlineNextRoundNumber }}</span>
        </div>
        <HostQueueEditorPanel :only-game-round-number="inlineNextRoundNumber" />
      </section>

      <!-- Finished Header Card -->
      <section v-if="resolvedStatus === RoomStatus.Finished" class="ms-card border-accent p-4">
        <div class="flex justify-between items-center flex-wrap gap-3">
          <div>
            <div class="text-xs uppercase text-accent font-semibold mb-1">
              Game Ended
            </div>
            <h2 class="text-xl font-bold mb-0">
              Final Standings ({{ resolvedTotalRounds }} Round{{
                resolvedTotalRounds === 1 ? '' : 's'
              }})
            </h2>
          </div>
          <div class="flex flex-wrap gap-2">
            <button
              type="button"
              class="ms-btn ms-btn-ghost"
              :disabled="resolvedBusyAction || resolvedScoreboardRevealed"
              @click="dispatchAction(session?.summary.revealScoreboard, () => emit('reveal-scoreboard'))"
            >
              <Eye :size="15" aria-hidden="true" />
              <span>{{ resolvedScoreboardRevealed ? 'Board Revealed' : 'Reveal All' }}</span>
            </button>
            <a
              v-if="replayHref"
              :href="replayHref"
              class="ms-btn ms-btn-ghost"
              @click.prevent="openReplay"
            >
              <Film :size="15" aria-hidden="true" />
              <span>Watch Replay</span>
            </a>
            <button
              type="button"
              class="ms-btn ms-btn-accent px-4"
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
        <div class="grid grid-cols-1 md:grid-cols-2 gap-3">
          <LeaderboardPanel
            :players="resolvedPrimaryBoardPlayers"
            :title="resolvedPrimaryBoardTitle"
            :max-entries="Math.max(15, resolvedPrimaryBoardPlayers.length)"
            show-last-song-points
          />
          <LeaderboardPanel
            :players="resolvedSecondaryBoardPlayers"
            :title="resolvedSecondaryBoardTitle"
            :max-entries="Math.max(15, resolvedSecondaryBoardPlayers.length)"
            show-last-song-points
          />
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
    <div class="lg:col-span-5 flex flex-col gap-3">
      <HostLiveFeedPanel
        :active-tab="rightPanelTab"
        :live-solve-feed="resolvedLiveSolveFeed"
        :public-chat-messages="props.publicChatMessages ?? []"
        :direct-chat-messages="props.directChatMessages ?? []"
        :unread-public-chat-count="props.unreadPublicChatCount ?? 0"
        :unread-direct-chat-count="props.unreadDirectChatCount ?? 0"
        :muted-chat-player-ids="props.mutedChatPlayerIds ?? []"
        :chat-sending="Boolean(props.chatSending)"
        @select-tab="selectRightPanelTab"
        @send-chat-announcement="emit('send-chat-announcement', $event)"
        @send-chat-reply="(text, recipientPlayerId, replyToMessageId) => emit('send-chat-reply', text, recipientPlayerId, replyToMessageId)"
        @resolve-chat-message="(messageId, isResolved) => emit('resolve-chat-message', messageId, isResolved)"
        @toggle-chat-mute="(playerId, isMuted) => emit('toggle-chat-mute', playerId, isMuted)"
      />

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

