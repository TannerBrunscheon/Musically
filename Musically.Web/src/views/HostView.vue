<script setup lang="ts">
import { onMounted, onServerPrefetch, onUnmounted, watch } from 'vue';
import { useRoute, useRouter } from 'vue-router';
import HostLobbyPanel from '@/components/host/HostLobbyPanel.vue';
import HostPlayingPanel from '@/components/host/HostPlayingPanel.vue';
import HostSetupPanel from '@/components/host/HostSetupPanel.vue';
import HostSummaryPanel from '@/components/host/HostSummaryPanel.vue';
import { LOBBY_PAGE_SIZE, useHostRoom } from '@/composables/useHostRoom';
import { useAuthStore } from '@/stores/useAuthStore';
import { RoomStatus } from '@/types/game';

const route = useRoute();
const router = useRouter();
const authStore = useAuthStore();
const host = useHostRoom(route, router, authStore);

watch(
  () => [route.query.spotifyConnected, route.query.spotifyError],
  () => {
    host.syncSpotifyQueryBanners();
  },
  { immediate: true },
);

watch(
  () => [authStore.initialized, authStore.isAuthenticated, route.params.roomCode],
  () => {
    if (authStore.initialized && !authStore.isAuthenticated && host.roomCode.value) {
      host.handlePlayAgain();
      return;
    }
    void host.maybeRecoverRouteRoom();
  },
  { immediate: true },
);

onServerPrefetch(() => host.probeMusicProviders());

onMounted(() => {
  host.registerHubListeners();
  if (!authStore.initialized) {
    void authStore.fetchMe().then(() => host.probeMusicProviders());
  } else {
    void host.probeMusicProviders();
  }
});

onUnmounted(() => {
  host.cleanup();
});

defineExpose({
  providerTypeInput: host.providerTypeInput,
  totalRoundsInput: host.totalRoundsInput,
  songsPerRoundInput: host.songsPerRoundInput,
  scoringModeInput: host.scoringModeInput,
  customizePerRound: host.customizePerRound,
  spotifyConfigured: host.spotifyConfigured,
  spotifyConnected: host.spotifyConnected,
  spotifyPlaylists: host.spotifyPlaylists,
  selectedSpotifyPlaylistId: host.selectedSpotifyPlaylistId,
  roomCode: host.roomCode,
  status: host.status,
  gameRoundNumber: host.gameRoundNumber,
  songsPerRound: host.songsPerRound,
  songNumber: host.songNumber,
  effectiveSongsInRound: host.effectiveSongsInRound,
  roundPlans: host.roundPlans,
  stageSummary: host.stageSummary,
  fullScoreboards: host.fullScoreboards,
  currentTitleMask: host.currentTitleMask,
  currentArtistMask: host.currentArtistMask,
  lobbyPlayersPage: host.lobbyPlayersPage,
  lobbyPage: host.lobbyPage,
  lobbyTotalPages: host.lobbyTotalPages,
  loadLobbyPlayersPage: host.loadLobbyPlayersPage,
  probeMusicProviders: host.probeMusicProviders,
  fetchSpotifyPlaylists: host.fetchSpotifyPlaylists,
  handleCreateRoom: host.handleCreateRoom,
  handleNextSong: host.handleNextSong,
  handleNextRound: host.handleNextRound,
  handleFinishGame: host.handleFinishGame,
  handleScoreboardRevealComplete: host.handleScoreboardRevealComplete,
  handleDisconnectSpotify: host.handleDisconnectSpotify,
  handleConnectSpotify: host.handleConnectSpotify,
});
</script>

<template>
  <div class="mx-auto w-100" style="max-width: 68rem">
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
      v-model:host-display-name="host.hostDisplayName.value"
      v-model:total-rounds-input="host.totalRoundsInput.value"
      v-model:songs-per-round-input="host.songsPerRoundInput.value"
      v-model:scoring-mode-input="host.scoringModeInput.value"
      v-model:provider-type-input="host.providerTypeInput.value"
      v-model:selected-spotify-playlist-id="host.selectedSpotifyPlaylistId.value"
      v-model:customize-per-round="host.customizePerRound.value"
      v-model:per-round-overrides="host.perRoundOverrides.value"
      v-model:auto-advance-enabled="host.autoAdvanceEnabled.value"
      v-model:summary-delay-seconds="host.summaryDelaySeconds.value"
      v-model:rejoin-code-input="host.rejoinCodeInput.value"
      :auth-display-name="authStore.displayName"
      :spotify-banner-success="host.spotifyBannerSuccess.value"
      :spotify-banner-error="host.spotifyBannerError.value"
      :error-message="host.errorMessage.value"
      :spotify-configured="host.spotifyConfigured.value"
      :spotify-connected="host.spotifyConnected.value"
      :spotify-drm-available="host.spotifyDrmAvailable.value"
      :spotify-playlists="host.spotifyPlaylists.value"
      :loading-spotify-playlists="host.loadingSpotifyPlaylists.value"
      :disconnecting-spotify="host.disconnectingSpotify.value"
      :busy-action="host.busyAction.value"
      :spotify-selection-missing="host.spotifySelectionMissing.value"
      @create-room="host.handleCreateRoom"
      @rejoin-room="host.rejoinOrRecoverRoom"
      @dismiss-spotify-success="host.spotifyBannerSuccess.value = null"
      @dismiss-spotify-error="host.spotifyBannerError.value = null"
      @connect-spotify="host.handleConnectSpotify"
      @disconnect-spotify="host.handleDisconnectSpotify"
      @refresh-spotify-playlists="host.fetchSpotifyPlaylists"
    />

    <div v-else class="d-flex flex-column gap-3">
      <!-- Top Header Bar -->
      <section class="ms-card p-3 p-md-4">
        <div class="d-flex justify-content-between align-items-center flex-wrap gap-3">
          <div class="d-flex align-items-center gap-3 flex-wrap">
            <div>
              <div class="small text-uppercase text-secondary fw-semibold">Room Code</div>
              <div class="fs-2 ms-room-code text-warning lh-1">{{ host.roomCode.value }}</div>
            </div>
            <span class="badge px-3 py-2" :class="host.statusBadge.value.cls">
              {{ host.statusBadge.value.text }}
            </span>
            <span
              v-if="host.gameRoundNumber.value > 0 || host.roundNumber.value > 0"
              class="badge text-bg-dark border border-secondary px-3 py-2"
            >
              Round {{ host.gameRoundNumber.value || host.roundNumber.value }} /
              {{ host.totalRounds.value }}
              <span class="text-info ms-1">
                &middot; Song {{ host.songNumber.value || 1 }} /
                {{ host.effectiveSongsInRound.value }}
              </span>
            </span>
            <span
              v-if="host.roundPlaylistName.value"
              class="badge text-bg-dark border border-secondary-subtle px-2 py-2 text-secondary"
            >
              <i class="bi bi-music-note-list me-1"></i>{{ host.roundPlaylistName.value }}
            </span>
            <span
              v-if="host.currentRoundPlan.value?.isCappedToPlaylist"
              class="badge text-bg-warning text-dark px-2 py-2"
            >
              <i class="bi bi-exclamation-triangle-fill me-1"></i>Capped to
              {{ host.currentRoundPlan.value.effectiveSongsCount }} songs
            </span>
            <span class="badge text-bg-dark border border-secondary px-3 py-2">
              <i class="bi bi-people-fill me-1 text-info"></i>{{ host.activePlayerCount.value }}
              players
            </span>
          </div>

          <div class="d-flex align-items-center gap-2 flex-wrap">
            <span v-if="host.reconnecting.value" class="badge text-bg-warning text-dark">
              <i class="bi bi-wifi-off me-1"></i>Reconnecting...
            </span>
            <button type="button" class="btn btn-sm btn-outline-light" @click="host.copyJoinLink">
              <i
                class="bi me-1"
                :class="host.copiedJoinLink.value ? 'bi-check-lg text-success' : 'bi-clipboard'"
              ></i>
              {{ host.copiedJoinLink.value ? 'Copied!' : 'Copy Join Link' }}
            </button>
          </div>
        </div>

        <div
          v-if="host.errorMessage.value"
          class="alert alert-danger py-2 px-3 mt-3 mb-0 small"
        >
          <i class="bi bi-exclamation-triangle-fill me-2"></i>{{ host.errorMessage.value }}
        </div>
      </section>

      <!-- Mid-Round Audio Resume / Gesture Prompt -->
      <section
        v-if="
          host.needsAudioResume.value &&
          (host.status.value === RoomStatus.Playing ||
            host.status.value === RoomStatus.Paused ||
            host.status.value === RoomStatus.Buffering)
        "
        class="alert alert-warning d-flex justify-content-between align-items-center flex-wrap gap-3 mb-0"
      >
        <div>
          <div class="fw-bold">
            <i class="bi bi-volume-up-fill me-2"></i>Audio Playback Needs User Interaction
          </div>
          <div class="small">
            {{
              host.audioErrorMessage.value ||
              'Browsers require a click after refresh or pause to resume speaker audio.'
            }}
          </div>
        </div>
        <button
          type="button"
          class="btn btn-dark fw-bold"
          :disabled="host.busyAction.value"
          @click="host.handleResumeAudioClick"
        >
          <i class="bi bi-play-fill me-1"></i>Click to Resume Audio
        </button>
      </section>

      <HostLobbyPanel
        v-if="host.status.value === RoomStatus.Lobby"
        v-model:auto-advance-enabled="host.autoAdvanceEnabled.value"
        v-model:summary-delay-seconds="host.summaryDelaySeconds.value"
        :room-code="host.roomCode.value"
        :join-url="host.joinUrl.value"
        :qr-code-data-url="host.qrCodeDataUrl.value"
        :busy-action="host.busyAction.value"
        :players="
          host.lobbyPlayersLoaded.value || host.lobbyPage.value > 1
            ? host.lobbyPlayersPage.value
            : host.topPlayers.value.slice(0, LOBBY_PAGE_SIZE)
        "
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
        v-else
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
    </div>
  </div>
</template>
