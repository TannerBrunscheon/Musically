<script setup lang="ts">
import { onMounted, watch } from 'vue';
import { useRoute, useRouter } from 'vue-router';
import HostLobbyPanel from '@/components/host/HostLobbyPanel.vue';
import HostPlayingPanel from '@/components/host/HostPlayingPanel.vue';
import HostSetupPanel from '@/components/host/HostSetupPanel.vue';
import HostSummaryPanel from '@/components/host/HostSummaryPanel.vue';
import { useHostGame } from '@/composables/useHostGame';
import { LOBBY_PAGE_SIZE } from '@/composables/useLobbyRoster';
import { useAuthStore } from '@/stores/useAuthStore';
import { RoomStatus, ScoringMode } from '@/types/game';

const route = useRoute();
const router = useRouter();
const authStore = useAuthStore();

const host = useHostGame(route, router, authStore);

watch(
  () => route.params.roomCode,
  () => {
    void host.maybeRecoverRouteRoom();
  },
);

onMounted(() => {
  host.registerHubListeners();
  void host.maybeRecoverRouteRoom();
  if (host.status.value === RoomStatus.Lobby && host.roomCode.value) {
    void host.loadLobbyPlayersPage(1);
  }
});

defineExpose({
  roomCode: host.roomCode,
  status: host.status,
  roundNumber: host.roundNumber,
  totalRounds: host.totalRounds,
  gameRoundNumber: host.gameRoundNumber,
  songsPerRound: host.songsPerRound,
  songNumber: host.songNumber,
  effectiveSongsInRound: host.effectiveSongsInRound,
  currentTitleMask: host.currentTitleMask,
  currentArtistMask: host.currentArtistMask,
  fullScoreboards: host.fullScoreboards,
  lobbyPlayersPage: host.lobbyPlayersPage,
  lobbyPage: host.lobbyPage,
  lobbyTotalPages: host.lobbyTotalPages,
  loadLobbyPlayersPage: host.loadLobbyPlayersPage,
});
</script>

<template>
  <div class="mx-auto w-100 d-flex flex-column gap-4" style="max-width: 68rem">
    <section
      v-if="!authStore.initialized"
      class="ms-card p-5 text-center mx-auto my-4"
      style="max-width: 34rem"
    >
      <div class="spinner-border text-warning mb-3" role="status">
        <span class="visually-hidden">Checking session...</span>
      </div>
      <p class="text-secondary mb-0">Verifying your host session...</p>
    </section>

    <section
      v-else-if="!authStore.isAuthenticated"
      class="ms-card p-4 p-md-5 text-center mx-auto my-4"
      style="max-width: 36rem"
    >
      <div class="mb-3">
        <i class="bi bi-broadcast-pin display-4 text-warning"></i>
      </div>
      <h1 class="h3 fw-bold mb-2">Sign In to Host a Room</h1>
      <p class="text-secondary mb-4">
        Hosts sign in with Logto to create rooms, stream audio through venue speakers, and recover
        active rounds seamlessly across browser refreshes.
      </p>
      <button
        type="button"
        class="btn btn-warning btn-lg fw-bold text-dark px-4"
        @click="authStore.login(route.fullPath || '/host')"
      >
        <i class="bi bi-box-arrow-in-right me-2"></i>Sign In with Logto
      </button>
    </section>

    <HostSetupPanel
      v-else-if="!host.roomCode.value"
      :auth-display-name="authStore.displayName"
      :error-message="host.errorMessage.value"
      :busy-action="host.busyAction.value"
      @create-room="host.createGameRoom"
      @rejoin-room="host.rejoinOrRecoverRoom"
      @clear-error="host.errorMessage.value = null"
    />

    <template v-else>
      <section class="ms-card p-3 p-md-4">
        <div class="d-flex flex-wrap align-items-center justify-content-between gap-3">
          <div class="d-flex flex-wrap align-items-center gap-3">
            <div>
              <div class="small text-uppercase text-secondary">Room Code</div>
              <div class="ms-room-code text-warning">{{ host.roomCode.value }}</div>
            </div>
            <div class="vr d-none d-sm-block"></div>
            <div>
              <div class="small text-uppercase text-secondary">Progress</div>
              <div class="fs-5 fw-bold">
                <template v-if="host.status.value === RoomStatus.Lobby">
                  {{ host.totalRounds.value }} rounds &times; {{ host.songsPerRound.value }} songs
                </template>
                <template v-else>
                  Round {{ host.gameRoundNumber.value || 1 }} of {{ host.totalRounds.value }}
                  &middot; Song {{ host.songNumber.value || 1 }} of
                  {{ host.effectiveSongsInRound.value }}
                </template>
              </div>
              <div v-if="host.roundPlaylistName.value" class="small text-info">
                <i class="bi bi-music-note-list me-1"></i>{{ host.roundPlaylistName.value }}
              </div>
            </div>
            <span class="badge fs-6" :class="host.statusBadge.value.cls">
              {{ host.statusBadge.value.text }}
            </span>
            <span
              class="badge text-bg-dark border border-secondary-subtle"
              :title="
                host.scoringMode.value === ScoringMode.Relative
                  ? 'Winner of each Round earns 1,000 Game pts'
                  : 'Round points sum into Game total'
              "
            >
              {{ host.scoringMode.value === ScoringMode.Relative ? 'Relative Scoring' : 'Absolute Scoring' }}
            </span>
            <span class="badge text-bg-dark border border-secondary-subtle">
              <i class="bi bi-people-fill me-1"></i>{{ host.activePlayerCount.value }} players
            </span>
            <span v-if="host.reconnecting.value" class="badge text-bg-warning text-dark">
              <i class="bi bi-wifi-off me-1"></i>Reconnecting...
            </span>
          </div>

          <div class="d-flex flex-wrap gap-2">
            <button type="button" class="btn btn-sm btn-outline-light" @click="host.copyJoinLink">
              <i
                class="bi"
                :class="host.copiedJoinLink.value ? 'bi-check2' : 'bi-clipboard'"
              ></i>
              {{ host.copiedJoinLink.value ? 'Copied!' : 'Copy Join Link' }}
            </button>
            <button
              v-if="
                host.status.value !== RoomStatus.Lobby && host.status.value !== RoomStatus.Finished
              "
              type="button"
              class="btn btn-sm btn-outline-danger"
              :disabled="host.busyAction.value"
              @click="host.handleFinishGame"
            >
              End Game
            </button>
          </div>
        </div>

        <div v-if="host.errorMessage.value" class="alert alert-danger py-2 small mt-3 mb-0">
          <i class="bi bi-exclamation-triangle-fill me-2"></i>{{ host.errorMessage.value }}
        </div>
        <div
          v-if="host.audioErrorMessage.value"
          class="alert alert-warning py-2 small mt-3 mb-0 d-flex justify-content-between align-items-center"
        >
          <span>
            <i class="bi bi-volume-mute-fill me-2"></i>{{ host.audioErrorMessage.value }}
          </span>
          <button
            v-if="host.needsAudioResume.value"
            type="button"
            class="btn btn-sm btn-warning fw-semibold text-dark"
            @click="host.handleResumeAudioClick"
          >
            Click to Resume Audio
          </button>
        </div>

        <div
          v-if="
            host.needsAudioResume.value &&
            !host.audioErrorMessage.value &&
            (host.status.value === RoomStatus.Paused || host.status.value === RoomStatus.Buffering)
          "
          class="alert alert-warning py-3 mt-3 mb-0 d-flex flex-wrap align-items-center justify-content-between gap-2"
        >
          <div>
            <strong>
              <i class="bi bi-volume-up-fill me-1"></i>Host audio playback requires a click.
            </strong>
            <div class="small">
              The round timer is paused for all players until speaker playback begins.
            </div>
          </div>
          <button
            type="button"
            class="btn btn-warning fw-bold text-dark"
            :disabled="host.busyAction.value"
            @click="host.handleResumeAudioClick"
          >
            <i class="bi bi-play-fill me-1"></i>Click to Resume Audio
          </button>
        </div>
      </section>

      <HostLobbyPanel
        v-if="host.status.value === RoomStatus.Lobby"
        v-model:auto-advance-enabled="host.autoAdvanceEnabled.value"
        v-model:summary-delay-seconds="host.summaryDelaySeconds.value"
        :room-code="host.roomCode.value"
        :join-url="host.joinUrl.value"
        :busy-action="host.busyAction.value"
        :players="host.lobbyPlayersPage.value"
        :active-player-count="host.activePlayerCount.value"
        :page="host.lobbyPage.value"
        :total-pages="host.lobbyTotalPages.value"
        :page-size="LOBBY_PAGE_SIZE"
        @auto-advance-change="host.handleAutoAdvanceChange"
        @start-round-one="host.handleEnableAudioAndStart"
        @update:page="host.loadLobbyPlayersPage"
      />

      <HostPlayingPanel
        v-else-if="
          host.status.value === RoomStatus.Buffering ||
          host.status.value === RoomStatus.Playing ||
          host.status.value === RoomStatus.Paused
        "
        :status="host.status.value"
        :time-remaining-ms="host.timeRemainingMs.value"
        :progress-percent="host.progressPercent.value"
        :current-title-mask="host.currentTitleMask.value"
        :current-artist-mask="host.currentArtistMask.value"
        :audio-status="host.audioStatus.value"
      />

      <HostSummaryPanel
        v-else-if="
          host.status.value === RoomStatus.SongSummary ||
          host.status.value === RoomStatus.RoundSummary ||
          host.status.value === RoomStatus.Finished
        "
        v-model:auto-advance-enabled="host.autoAdvanceEnabled.value"
        v-model:summary-delay-seconds="host.summaryDelaySeconds.value"
        :status="host.status.value"
        :game-round-number="host.gameRoundNumber.value"
        :round-number="host.roundNumber.value"
        :total-rounds="host.totalRounds.value"
        :song-number="host.songNumber.value"
        :effective-songs-in-round="host.effectiveSongsInRound.value"
        :has-more-songs-in-round="host.hasMoreSongsInRound.value"
        :is-final-round="host.isFinalRound.value"
        :round-summary="host.roundSummary.value"
        :primary-board-title="host.primaryBoardTitle.value"
        :secondary-board-title="host.secondaryBoardTitle.value"
        :primary-board-players="host.primaryBoardPlayers.value"
        :secondary-board-players="host.secondaryBoardPlayers.value"
        :summary-remaining-ms="host.summaryRemainingMs.value"
        :busy-action="host.busyAction.value"
        @auto-advance-change="host.handleAutoAdvanceChange"
        @next-song="host.handleNextSong"
        @next-round="host.handleNextRound"
        @finish-game="host.handleFinishGame"
        @play-again="host.handlePlayAgain"
        @reveal-complete="host.handleScoreboardRevealComplete"
      />
    </template>
  </div>
</template>
