<script setup lang="ts">
import { onMounted, ref, shallowRef, watch } from 'vue';
import { useRoute, useRouter } from 'vue-router';
import HostAdminMonitorPanel from '@/components/host/HostAdminMonitorPanel.vue';
import HostLobbyPanel from '@/components/host/HostLobbyPanel.vue';
import HostModerationPanel from '@/components/host/HostModerationPanel.vue';
import HostQueueEditorPanel from '@/components/host/HostQueueEditorPanel.vue';
import HostSettingsPanel, {
  type HostSettingsSavePayload,
} from '@/components/host/HostSettingsPanel.vue';
import HostSetupPanel from '@/components/host/HostSetupPanel.vue';
import HostStageControlsBar from '@/components/host/HostStageControlsBar.vue';
import { useHostGame } from '@/composables/useHostGame';
import { LOBBY_PAGE_SIZE } from '@/composables/useLobbyRoster';
import { useAuthStore } from '@/stores/useAuthStore';
import {
  type MusicProviderInfo,
  RoomStatus,
  ScoringMode,
  type SpotifyPlaylistSummary,
} from '@/types/game';
import { fetchJson } from '@/utils/sessionStorage';

const route = useRoute();
const router = useRouter();
const authStore = useAuthStore();

const host = useHostGame(route, router, authStore);
const activeConsoleTab = ref<'console' | 'queue' | 'players' | 'settings'>('console');
const savingSettings = ref(false);
const spotifyConnectedForQueue = ref(false);
const spotifyPlaylistsForQueue = shallowRef<SpotifyPlaylistSummary[]>([]);
let loadedQueuePlaylists = false;

async function ensureQueuePlaylistsLoaded(): Promise<void> {
  if (loadedQueuePlaylists || !authStore.isAuthenticated) {
    return;
  }
  loadedQueuePlaylists = true;
  try {
    const providers = await fetchJson<MusicProviderInfo[]>('/api/music/providers');
    const spotify = providers.find((p) => p.providerType === 'spotify');
    spotifyConnectedForQueue.value = Boolean(spotify?.configured && spotify?.connected);
    if (spotifyConnectedForQueue.value) {
      spotifyPlaylistsForQueue.value = await fetchJson<SpotifyPlaylistSummary[]>(
        '/api/music/spotify/playlists',
      );
    }
  } catch {
    spotifyConnectedForQueue.value = false;
    spotifyPlaylistsForQueue.value = [];
  }
}

function selectConsoleTab(tab: 'console' | 'queue' | 'players' | 'settings'): void {
  activeConsoleTab.value = tab;
  if (tab === 'queue') {
    if (!host.queue.value && !host.queueLoading.value) {
      void host.loadQueue();
    }
    void ensureQueuePlaylistsLoaded();
  } else if (tab === 'players') {
    void host.loadModerationRoster(host.moderationPage.value);
  } else if (tab === 'settings') {
    void host.refreshOutputDevices();
  }
}

async function handleSaveSettings(payload: HostSettingsSavePayload): Promise<void> {
  savingSettings.value = true;
  try {
    if (payload.speakerDeviceId) {
      await host.setSpeakerDevice(payload.speakerDeviceId);
    }
    if (payload.options) {
      await host.handleUpdateRoomOptions(payload.options);
    }
  } finally {
    savingSettings.value = false;
  }
}

watch(
  () => host.roomCode.value,
  (code) => {
    if (!code) {
      activeConsoleTab.value = 'console';
    }
  },
);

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
  displayToken: host.displayToken,
  stageUrl: host.stageUrl,
  status: host.status,
  roundNumber: host.roundNumber,
  totalRounds: host.totalRounds,
  gameRoundNumber: host.gameRoundNumber,
  songsPerRound: host.songsPerRound,
  songNumber: host.songNumber,
  effectiveSongsInRound: host.effectiveSongsInRound,
  currentTitleMask: host.currentTitleMask,
  currentArtistMask: host.currentArtistMask,
  hostActiveSong: host.hostActiveSong,
  liveSolveFeed: host.liveSolveFeed,
  fullScoreboards: host.fullScoreboards,
  lobbyPlayersPage: host.lobbyPlayersPage,
  lobbyPage: host.lobbyPage,
  lobbyTotalPages: host.lobbyTotalPages,
  loadLobbyPlayersPage: host.loadLobbyPlayersPage,
  queue: host.queue,
  moderationRoster: host.moderationRoster,
  scoringMode: host.scoringMode,
  endSongEarlyEnabled: host.endSongEarlyEnabled,
  autoAdvanceEnabled: host.autoAdvanceEnabled,
  summaryDelaySeconds: host.summaryDelaySeconds,
  scoreboardRevealIntervalMs: host.scoreboardRevealIntervalMs,
  activeConsoleTab,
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
              <div class="small text-secondary d-flex flex-wrap align-items-center gap-2">
                <span class="d-inline-flex align-items-center gap-1 text-light fw-medium">
                  <span
                    class="ms-status-dot"
                    :class="
                      host.status.value === RoomStatus.Playing
                        ? 'bg-success'
                        : host.status.value === RoomStatus.Paused
                          ? 'bg-warning'
                          : 'bg-info'
                    "
                  ></span>
                  {{ host.statusBadge.value.text }}
                </span>
                <span>&middot;</span>
                <span
                  :title="
                    host.scoringMode.value === ScoringMode.Relative
                      ? 'Winner of each Round earns 1,000 Game pts'
                      : 'Round points sum into Game total'
                  "
                >
                  {{ host.scoringMode.value === ScoringMode.Relative ? 'Relative' : 'Absolute' }}
                </span>
                <span>&middot;</span>
                <span>{{ host.activePlayerCount.value }} players</span>
                <template v-if="host.roundPlaylistName.value">
                  <span>&middot;</span>
                  <span class="text-light">{{ host.roundPlaylistName.value }}</span>
                </template>
                <template v-if="host.reconnecting.value">
                  <span>&middot;</span>
                  <span class="text-warning">Reconnecting...</span>
                </template>
              </div>
            </div>
          </div>

          <div class="d-flex flex-wrap gap-2">
            <button type="button" class="btn btn-sm ms-btn-ghost" @click="host.copyJoinLink">
              {{ host.copiedJoinLink.value ? 'Copied Join Link' : 'Copy Join Link' }}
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

      <HostStageControlsBar
        :stage-url="host.stageUrl.value"
        :copied-stage-link="host.copiedStageLink.value"
        :busy-action="host.busyAction.value"
        @open-stage="host.openStageDisplay"
        @copy-stage-link="host.copyStageLink"
        @regenerate-stage-link="host.handleRegenerateDisplayLink"
      />

      <!-- Console / Song Queue View Switcher -->
      <div class="d-flex align-items-center justify-content-between flex-wrap gap-2">
        <div class="ms-tab-bar" role="tablist" aria-label="Host Console Sections">
          <button
            type="button"
            role="tab"
            class="ms-tab-btn"
            :class="{ 'ms-tab-btn--active': activeConsoleTab === 'console' }"
            :aria-selected="activeConsoleTab === 'console'"
            @click="selectConsoleTab('console')"
          >
            {{ host.status.value === RoomStatus.Lobby ? 'Lobby' : 'Live Console' }}
          </button>
          <button
            type="button"
            role="tab"
            class="ms-tab-btn"
            :class="{ 'ms-tab-btn--active': activeConsoleTab === 'queue' }"
            :aria-selected="activeConsoleTab === 'queue'"
            @click="selectConsoleTab('queue')"
          >
            Song Queue
            <span v-if="host.upcomingSongCount.value > 0" class="text-secondary ms-1 font-monospace">
              ({{ host.upcomingSongCount.value }})
            </span>
          </button>
          <button
            type="button"
            role="tab"
            class="ms-tab-btn"
            :class="{ 'ms-tab-btn--active': activeConsoleTab === 'players' }"
            :aria-selected="activeConsoleTab === 'players'"
            @click="selectConsoleTab('players')"
          >
            Players
            <span class="text-secondary ms-1 font-monospace">
              ({{ host.activePlayerCount.value }})
            </span>
          </button>
          <button
            type="button"
            role="tab"
            class="ms-tab-btn"
            :class="{ 'ms-tab-btn--active': activeConsoleTab === 'settings' }"
            :aria-selected="activeConsoleTab === 'settings'"
            @click="selectConsoleTab('settings')"
          >
            <i class="bi bi-sliders me-1"></i>Settings
          </button>
        </div>
      </div>

      <HostQueueEditorPanel
        v-if="activeConsoleTab === 'queue'"
        :queue="host.queue.value"
        :loading="host.queueLoading.value"
        :busy="host.queueBusy.value"
        :error-message="host.queueError.value"
        :spotify-connected="spotifyConnectedForQueue"
        :spotify-playlists="spotifyPlaylistsForQueue"
        :search-round-tracks="host.searchRoundTracks"
        @refresh="host.loadQueue"
        @move-song="host.moveSongInRound"
        @replace-song="host.replaceSongInRound"
        @add-song="host.addSongToRound"
        @remove-song="host.removeSongFromRound"
        @set-song-count="host.setRoundSongCount"
        @shuffle-round="host.shuffleRound"
        @change-playlist="host.changeRoundPlaylist"
      />

      <HostModerationPanel
        v-else-if="activeConsoleTab === 'players'"
        v-model:search-query="host.moderationSearch.value"
        :roster="host.moderationRoster.value"
        :status="host.status.value"
        :loading="host.moderationLoading.value"
        :busy="host.moderationBusy.value"
        :error-message="host.moderationError.value"
        @refresh="(page) => host.loadModerationRoster(page)"
        @search="(q) => host.loadModerationRoster(1, q)"
        @page-change="(page) => host.loadModerationRoster(page)"
        @adjust-score="host.adjustPlayerScore"
        @kick-player="host.kickPlayer"
      />

      <HostSettingsPanel
        v-else-if="activeConsoleTab === 'settings'"
        :status="host.status.value"
        :busy-action="host.busyAction.value || savingSettings"
        :scoring-mode="host.scoringMode.value"
        :end-song-early-enabled="host.endSongEarlyEnabled.value"
        :auto-advance-enabled="host.autoAdvanceEnabled.value"
        :summary-delay-seconds="host.summaryDelaySeconds.value"
        :scoreboard-reveal-interval-ms="host.scoreboardRevealIntervalMs.value"
        :playback-provider="host.playbackProvider.value"
        :audio-status="host.audioStatus.value"
        :can-select-speaker="host.canSelectSpeaker.value"
        :output-devices="host.outputDevices.value"
        :selected-output-device-id="host.selectedOutputDeviceId.value"
        @save-settings="handleSaveSettings"
        @refresh-speakers="host.refreshOutputDevices"
      />

      <HostLobbyPanel
        v-else-if="host.status.value === RoomStatus.Lobby"
        :room-code="host.roomCode.value"
        :join-url="host.joinUrl.value"
        :busy-action="host.busyAction.value"
        :players="host.lobbyPlayersPage.value"
        :active-player-count="host.activePlayerCount.value"
        :page="host.lobbyPage.value"
        :total-pages="host.lobbyTotalPages.value"
        :page-size="LOBBY_PAGE_SIZE"
        @start-round-one="host.handleEnableAudioAndStart"
        @update:page="host.loadLobbyPlayersPage"
      />

      <HostAdminMonitorPanel
        v-else
        :status="host.status.value"
        :game-round-number="host.gameRoundNumber.value"
        :round-number="host.roundNumber.value"
        :total-rounds="host.totalRounds.value"
        :song-number="host.songNumber.value"
        :effective-songs-in-round="host.effectiveSongsInRound.value"
        :has-more-songs-in-round="host.hasMoreSongsInRound.value"
        :is-final-round="host.isFinalRound.value"
        :time-remaining-ms="host.timeRemainingMs.value"
        :progress-percent="host.progressPercent.value"
        :current-title-mask="host.currentTitleMask.value"
        :current-artist-mask="host.currentArtistMask.value"
        :audio-status="host.audioStatus.value"
        :host-active-song="host.hostActiveSong.value"
        :live-solve-feed="host.liveSolveFeed.value"
        :round-summary="host.roundSummary.value"
        :primary-board-title="host.primaryBoardTitle.value"
        :secondary-board-title="host.secondaryBoardTitle.value"
        :primary-board-players="host.primaryBoardPlayers.value"
        :secondary-board-players="host.secondaryBoardPlayers.value"
        :top-players="host.topPlayers.value"
        :summary-remaining-ms="host.summaryRemainingMs.value"
        :scoreboard-revealed="host.scoreboardRevealed.value"
        :auto-advance-enabled="host.autoAdvanceEnabled.value"
        :summary-delay-seconds="host.summaryDelaySeconds.value"
        :busy-action="host.busyAction.value"
        @pause-playback="host.handlePausePlayback"
        @resume-audio="host.handleResumeAudioClick"
        @skip-song="host.handleSkipCurrentSong"
        @next-song="host.handleNextSong"
        @next-round="host.handleNextRound"
        @finish-game="host.handleFinishGame"
        @reveal-scoreboard="host.handleRevealScoreboard"
        @play-again="host.handlePlayAgain"
      />
    </template>
  </div>
</template>
