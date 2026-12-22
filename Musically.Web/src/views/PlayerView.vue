<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, shallowRef, watch } from 'vue';
import { useRoute, useRouter } from 'vue-router';
import LeaderboardPanel from '@/components/LeaderboardPanel.vue';
import PlayerChatDrawer from '@/components/player/PlayerChatDrawer.vue';
import PlayerJoinForm from '@/components/player/PlayerJoinForm.vue';
import PlayerRaffleDrawer from '@/components/player/PlayerRaffleDrawer.vue';
import PlayerTeamLobbyCard from '@/components/player/PlayerTeamLobbyCard.vue';
import PlayerThemeGuessCard from '@/components/player/PlayerThemeGuessCard.vue';
import PlayerPlayingPanel from '@/components/player/PlayerPlayingPanel.vue';
import PlayerSummaryPanel from '@/components/player/PlayerSummaryPanel.vue';
import { PENDING_GUEST_CLAIM_KEY } from '@/composables/useGuestClaim';
import { useMobileViewport } from '@/composables/player/useMobileViewport';
import {
  readSavedActiveRoom,
  type SavedActiveRoom,
  usePlayerGame,
} from '@/composables/player/usePlayerGame';
import { useRoomChat } from '@/composables/chat/useRoomChat';
import { gameHubClient } from '@/services/gameHubClient';
import { useAuthStore } from '@/stores/useAuthStore';
import { CompetitionFormat, DEFAULT_CHAT_OPTIONS, RoomStatus } from '@/types/game';
import { normalizeRoomCode } from '@/utils/sessionStorage';

const route = useRoute();
const router = useRouter();
const authStore = useAuthStore();

const player = usePlayerGame(route, router);
const viewport = useMobileViewport();

const chatOpen = shallowRef(false);
const chatVisibility = shallowRef<{ open: boolean; tab: 'public' | 'direct' }>({
  open: false,
  tab: 'public',
});

const totalChatUnread = computed(
  () => roomChat.unreadPublicCount.value + roomChat.unreadDirectCount.value,
);

function syncBodyRoomClass(inRoom: boolean): void {
  if (typeof document !== 'undefined') {
    document.body.classList.toggle('ms-player-in-room', inRoom);
  }
}

watch(
  () => Boolean(player.joinedRoomCode.value),
  (inRoom) => syncBodyRoomClass(inRoom),
  { immediate: true },
);

onBeforeUnmount(() => {
  syncBodyRoomClass(false);
});

function toggleHeaderChat(): void {
  chatOpen.value = !chatOpen.value;
}

const roomChat = useRoomChat({
  hub: gameHubClient,
  role: 'player',
  getRoomCode: () => player.joinedRoomCode.value,
  getPlayerSessionId: () => player.playerSessionId,
  isPublicVisible: () => chatVisibility.value.open && chatVisibility.value.tab === 'public',
  isDirectVisible: () => chatVisibility.value.open && chatVisibility.value.tab === 'direct',
});

const playerChatOptions = computed(() => player.roomOptions.value?.chat ?? DEFAULT_CHAT_OPTIONS);
const isActiveSongPhase = computed(
  () =>
    player.status.value === RoomStatus.Buffering ||
    player.status.value === RoomStatus.Playing ||
    player.status.value === RoomStatus.Paused,
);

watch(
  () => player.joinedRoomCode.value,
  (code) => {
    if (code) {
      void roomChat.loadHistory();
    } else {
      roomChat.reset();
    }
  },
);

let deferredJoinAfterClaim: SavedActiveRoom | null = null;

async function processPendingGuestClaimAndRejoin(): Promise<void> {
  player.clearPendingClaimFlag();
  try {
    const res = await authStore.claimGuest(player.playerSessionId, true);
    if (res.displayName) {
      player.handleAdoptedDisplayName(res.displayName);
    }
  } catch {
    // Non-fatal: still rejoin the room cleanly even if claim failed after login redirect.
  }

  const pendingRoom = deferredJoinAfterClaim;
  deferredJoinAfterClaim = null;
  if (pendingRoom && !player.joinedRoomCode.value) {
    const targetName = authStore.displayName || pendingRoom.displayName;
    await player.joinRoom(pendingRoom.roomCode, targetName);
  }
}

watch(
  () => [authStore.initialized, authStore.isAuthenticated] as const,
  ([initialized, authenticated]) => {
    if (!initialized) {
      return;
    }
    if (globalThis.sessionStorage?.getItem(PENDING_GUEST_CLAIM_KEY) === 'true') {
      if (authenticated) {
        void processPendingGuestClaimAndRejoin();
      } else {
        player.clearPendingClaimFlag();
        const pendingRoom = deferredJoinAfterClaim;
        deferredJoinAfterClaim = null;
        if (pendingRoom && !player.joinedRoomCode.value) {
          void player.joinRoom(pendingRoom.roomCode, pendingRoom.displayName);
        }
      }
    }
  },
);

onMounted(() => {
  player.registerHubListeners();

  const routeCode =
    typeof route.params.roomCode === 'string' ? normalizeRoomCode(route.params.roomCode) : '';
  const activeSaved = readSavedActiveRoom();
  const hasPendingClaim = globalThis.sessionStorage?.getItem(PENDING_GUEST_CLAIM_KEY) === 'true';
  if (activeSaved && (!routeCode || routeCode === activeSaved.roomCode)) {
    if (hasPendingClaim) {
      deferredJoinAfterClaim = activeSaved;
      if (authStore.initialized && authStore.isAuthenticated) {
        void processPendingGuestClaimAndRejoin();
      }
    } else {
      void player.joinRoom(activeSaved.roomCode, activeSaved.displayName);
    }
  }
});

defineExpose({
  playerSessionId: player.playerSessionId,
  joinedRoomCode: player.joinedRoomCode,
  joinedDisplayName: player.joinedDisplayName,
  kickedMessage: player.kickedMessage,
  status: player.status,
  roundNumber: player.roundNumber,
  totalRounds: player.totalRounds,
  gameRoundNumber: player.gameRoundNumber,
  songsPerRound: player.songsPerRound,
  songNumber: player.songNumber,
  effectiveSongsInRound: player.effectiveSongsInRound,
  currentTitleMask: player.currentTitleMask,
  currentArtistMask: player.currentArtistMask,
  fullScoreboards: player.fullScoreboards,
});
</script>

<template>
  <div
    class="mx-auto ms-player-root"
    :class="{ 'ms-keyboard-open': viewport.isKeyboardOpen.value }"
    style="max-width: 44rem; width: 100%"
  >
    <section
      v-if="player.kickedMessage.value && !player.joinedRoomCode.value"
      class="ms-card p-4 p-md-5 text-center my-4"
    >
      <h1 class="h4 fw-bold text-warning mb-2">{{ player.kickedMessage.value }}</h1>
      <p class="text-secondary small mb-3">
        The host removed you from this room. You can join a different room below.
      </p>
      <button
        type="button"
        class="btn btn-sm ms-btn-ghost"
        @click="player.kickedMessage.value = null; player.joinError.value = null"
      >
        Join Another Room
      </button>
    </section>

    <PlayerJoinForm
      v-else-if="!player.joinedRoomCode.value"
      :joining="player.joining.value"
      :join-error="player.joinError.value"
      @join-room="player.joinRoom($event.roomCode, $event.displayName)"
    />

    <div v-else class="d-flex flex-column gap-2 gap-md-3">
      <section
        class="ms-card ms-player-sticky-header px-3 py-2 py-md-3 d-flex justify-content-between align-items-center gap-2"
        data-testid="player-room-header"
      >
        <div class="d-flex align-items-center gap-3 min-w-0">
          <div class="d-flex flex-column min-w-0">
            <span class="ms-header-eyebrow">
              <template v-if="player.status.value === RoomStatus.Lobby">Format</template>
              <template v-else>
                Round {{ player.gameRoundNumber.value || 1 }}/{{ player.totalRounds.value }}
              </template>
            </span>
            <span class="ms-header-value text-light text-nowrap">
              <template v-if="player.status.value === RoomStatus.Lobby">
                {{ player.totalRounds.value }}&times;{{ player.songsPerRound.value }} Lobby
              </template>
              <template v-else>
                Song {{ player.songNumber.value || 1 }}/{{ player.effectiveSongsInRound.value }}
              </template>
            </span>
          </div>

          <span class="ms-header-divider" aria-hidden="true"></span>

          <div class="d-flex flex-column">
            <span class="ms-header-eyebrow">Score</span>
            <span class="ms-header-value text-warning text-nowrap">
              {{ player.callerTotalScore.value.toLocaleString() }}
            </span>
          </div>

          <span class="badge text-bg-dark border border-secondary-subtle d-none d-md-inline text-truncate ms-1">
            {{ player.joinedDisplayName.value }}
          </span>
        </div>

        <div class="d-flex align-items-center gap-1 gap-md-2 flex-shrink-0">
          <span
            v-if="player.reconnecting.value"
            class="badge text-bg-danger d-none d-md-inline"
            aria-label="Reconnecting to room"
          >
            Reconnecting
          </span>
          <button
            type="button"
            class="btn ms-header-icon-btn ms-touch-target d-md-none position-relative p-0"
            :aria-expanded="chatOpen"
            aria-label="Toggle room chat"
            data-testid="player-header-chat-btn"
            @click="toggleHeaderChat"
          >
            <i class="bi bi-chat-dots-fill fs-5"></i>
            <span
              v-if="totalChatUnread > 0 && !chatOpen"
              class="position-absolute top-0 end-0 translate-middle-y badge rounded-pill text-bg-danger"
              style="font-size: 0.62rem; margin-top: 0.55rem"
            >
              {{ totalChatUnread }}
            </span>
          </button>
          <button
            type="button"
            class="btn ms-header-icon-btn ms-touch-target p-0 px-md-3"
            title="Leave room"
            aria-label="Leave room"
            data-testid="player-leave-btn"
            @click="player.handleLeaveRoom"
          >
            <span class="d-none d-md-inline small fw-semibold">Leave</span>
            <i class="bi bi-box-arrow-right d-md-none fs-5" aria-hidden="true"></i>
          </button>
        </div>
      </section>

      <div
        v-if="player.reconnecting.value"
        class="alert alert-danger py-1 px-3 small mb-0 d-md-none d-flex align-items-center gap-2"
        role="status"
      >
        <span class="spinner-border spinner-border-sm" aria-hidden="true"></span>
        <span>Reconnecting to room...</span>
      </div>

      <PlayerThemeGuessCard
        v-if="player.roundTheme.value?.isThemeRound"
        :theme-state="player.roundTheme.value"
        :busy="player.reconnecting.value"
        @submit-guess="player.submitThemeGuess"
      />

      <PlayerRaffleDrawer
        :tickets="player.raffleTickets.value"
        :active-draw="player.activeRaffleDraw.value"
        :toast-message="player.raffleToastMessage.value"
        :claiming="player.claimingRaffle.value"
        @claim-ticket="player.claimRaffleTicket"
        @dismiss-toast="player.dismissRaffleToast"
      />

      <section
        v-if="player.status.value === RoomStatus.Lobby"
        class="ms-card p-4 text-center d-flex flex-column gap-3"
      >
        <div>
          <i class="bi bi-hourglass-split display-5 text-info"></i>
          <h2 class="h4 fw-bold mt-2 mb-1">You're in the Lobby!</h2>
          <p v-if="player.matchSettings.value.eventTitle" class="text-warning small fw-semibold mb-1">
            {{ player.matchSettings.value.eventTitle }}
          </p>
          <p class="text-secondary small mb-0">
            Waiting for the host to enable audio and start Round 1...
          </p>
        </div>
        <PlayerTeamLobbyCard
          :match-settings="player.matchSettings.value"
          :teams="player.teams.value"
          :my-team-id="player.myTeamId.value"
          :is-lobby="true"
          :busy="player.teamBusy.value"
          :error-message="player.teamError.value"
          @create-team="player.createTeam"
          @join-team="player.joinTeam"
          @rename-team="player.renameTeam"
          @leave-team="player.leaveTeam"
        />
        <LeaderboardPanel
          :players="player.topPlayers.value"
          :title="player.matchSettings.value.competitionFormat === CompetitionFormat.Teams ? 'Teams & Players Joined' : 'Players Joined'"
          :highlight-display-name="player.joinedDisplayName.value"
        />
      </section>

      <section
        v-else-if="player.status.value === RoomStatus.Buffering"
        class="ms-card p-4 text-center"
      >
        <div class="spinner-border text-warning mb-2" role="status"></div>
        <h2 class="h5 fw-bold mb-1">Loading Track...</h2>
        <p class="text-secondary small mb-0">
          Host speakers are buffering the audio. Get ready!
        </p>
      </section>

      <PlayerPlayingPanel
        v-else-if="
          player.status.value === RoomStatus.Playing || player.status.value === RoomStatus.Paused
        "
        :joined-room-code="player.joinedRoomCode.value"
        :current-round-id="player.currentRoundId.value"
        :player-session-id="player.playerSessionId"
        :status="player.status.value"
        :time-remaining-ms="player.timeRemainingMs.value"
        :progress-percent="player.progressPercent.value"
        :current-title-mask="player.currentTitleMask.value"
        :current-artist-mask="player.currentArtistMask.value"
        :has-solved-title="player.hasSolvedTitle.value"
        :has-solved-artist="player.hasSolvedArtist.value"
        :has-solved-current-song="player.hasSolvedCurrentSong.value"
        :has-passed-current-song="player.hasPassedCurrentSong.value"
        :allow-player-pass="player.allowPlayerPass.value"
        :personal-outcome="player.personalOutcome.value"
        @pass="player.passCurrentSong"
      />

      <PlayerSummaryPanel
        v-else
        :room-code="player.joinedRoomCode.value"
        :player-session-id="player.playerSessionId"
        :status="player.status.value"
        :game-round-number="player.gameRoundNumber.value"
        :round-number="player.roundNumber.value"
        :total-rounds="player.totalRounds.value"
        :song-number="player.songNumber.value"
        :round-summary="player.roundSummary.value"
        :personal-outcome="player.personalOutcome.value"
        :has-solved-current-song="player.hasSolvedCurrentSong.value"
        :caller-total-score="player.callerTotalScore.value"
        :caller-round-score="player.callerRoundScore.value"
        :rounds-solved-count="player.roundsSolvedCount.value"
        :primary-placement-rank="player.primaryPlacementRank.value"
        :secondary-placement-rank="player.secondaryPlacementRank.value"
        :final-rank="player.finalRank.value"
        :primary-board-title="player.primaryBoardTitle.value"
        :secondary-board-title="player.secondaryBoardTitle.value"
        :primary-board-players="player.primaryBoardPlayers.value"
        :secondary-board-players="player.secondaryBoardPlayers.value"
        :joined-display-name="player.joinedDisplayName.value"
        :hide-live-scores-until-summary="player.hideLiveScoresUntilSummary.value"
        @leave-room="player.handleLeaveRoom"
        @adopted-display-name="player.handleAdoptedDisplayName"
      />

      <PlayerChatDrawer
        v-model:open="chatOpen"
        hide-mobile-trigger
        :public-messages="roomChat.publicMessages.value"
        :direct-messages="roomChat.directMessages.value"
        :unread-public-count="roomChat.unreadPublicCount.value"
        :unread-direct-count="roomChat.unreadDirectCount.value"
        :is-caller-muted="roomChat.isCallerMuted.value"
        :chat-enabled="playerChatOptions.enabled"
        :allow-public-during-active-play="playerChatOptions.allowPublicChatDuringActivePlay"
        :global-mute="playerChatOptions.globalMute"
        :is-active-song-phase="isActiveSongPhase"
        :last-rejection="roomChat.lastRejection.value"
        :sending="roomChat.sending.value"
        @send="(text, channel) => roomChat.sendPlayerMessage(text, channel)"
        @clear-public-unread="roomChat.clearPublicUnread"
        @clear-direct-unread="roomChat.clearDirectUnread"
        @clear-rejection="roomChat.clearRejection"
        @visibility-change="chatVisibility = $event"
      />
    </div>
  </div>
</template>
