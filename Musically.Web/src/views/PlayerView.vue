<script setup lang="ts">
import { computed, onMounted, shallowRef, watch } from 'vue';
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

const chatVisibility = shallowRef<{ open: boolean; tab: 'public' | 'direct' }>({
  open: false,
  tab: 'public',
});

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
  <div class="mx-auto" style="max-width: 44rem">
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

    <div v-else class="d-flex flex-column gap-3">
      <section class="ms-card p-3 d-flex flex-wrap justify-content-between align-items-center gap-2">
        <div>
          <span class="small text-uppercase text-secondary me-2">Room</span>
          <strong class="ms-room-code fs-5 text-warning">{{ player.joinedRoomCode.value }}</strong>
          <span class="badge text-bg-dark border border-secondary-subtle ms-2">
            {{ player.joinedDisplayName.value }}
          </span>
        </div>
        <div class="d-flex align-items-center gap-2">
          <span class="small text-secondary">
            <template v-if="player.status.value === RoomStatus.Lobby">
              {{ player.totalRounds.value }} &times; {{ player.songsPerRound.value }}
            </template>
            <template v-else>
              Rd {{ player.gameRoundNumber.value || 1 }}/{{ player.totalRounds.value }} &middot; Song
              {{ player.songNumber.value || 1 }}/{{ player.effectiveSongsInRound.value }}
            </template>
          </span>
          <span class="badge text-bg-warning text-dark">
            {{ player.callerTotalScore.value.toLocaleString() }} pts
          </span>
          <span v-if="player.reconnecting.value" class="badge text-bg-danger">Reconnecting</span>
          <button
            type="button"
            class="btn btn-sm btn-outline-secondary"
            title="Leave room"
            @click="player.handleLeaveRoom"
          >
            Leave
          </button>
        </div>
      </section>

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
