<script setup lang="ts">
import {
  AlertTriangle,
  Lock,
  LogIn,
  Play,
  Radio,
  Sliders,
  SlidersVertical,
  Volume2,
  VolumeX,
} from '@lucide/vue';
import { onBeforeUnmount, onMounted, onScopeDispose, shallowRef, useTemplateRef, watch } from 'vue';
import { useRoute, useRouter } from 'vue-router';
import HostAdminMonitorPanel from '@/components/host/live/HostAdminMonitorPanel.vue';
import HostGameRulesPanel from '@/components/host/rules/HostGameRulesPanel.vue';
import HostLobbyPanel from '@/components/host/live/HostLobbyPanel.vue';
import HostModerationPanel from '@/components/host/live/HostModerationPanel.vue';
import HostThemeGuessesPanel from '@/components/host/live/HostThemeGuessesPanel.vue';
import HostQueueEditorPanel from '@/components/host/queue/HostQueueEditorPanel.vue';
import HostSettingsPanel from '@/components/host/rules/HostSettingsPanel.vue';
import HostSetupPanel from '@/components/host/setup/HostSetupPanel.vue';
import HostStageControlsBar from '@/components/host/live/HostStageControlsBar.vue';
import { useRoomChat } from '@/composables/chat/useRoomChat';
import { provideHostSession } from '@/composables/host/hostSessionContext';
import { useHostGame } from '@/composables/host/useHostGame';
import { gameHubClient } from '@/services/gameHubClient';
import { useAuthStore } from '@/stores/useAuthStore';
import { CompetitionFormat, type RoomQueueDto, RoomStatus, ScoringMode } from '@/types/game';
import { handleTablistKeydown } from '@/utils/tablistKeys';

const route = useRoute();
const router = useRouter();
const authStore = useAuthStore();

const host = useHostGame(route, router, authStore);
provideHostSession(host.sessionContext);

const HOST_CONSOLE_TABS = ['console', 'queue', 'players', 'settings', 'rules'] as const;
const activeConsoleTab = shallowRef<'console' | 'rules' | 'queue' | 'players' | 'settings'>('console');

function handleConsoleTabKeydown(event: KeyboardEvent): void {
  handleTablistKeydown(event, HOST_CONSOLE_TABS, activeConsoleTab.value, (next) => {
    activeConsoleTab.value = next;
  });
}
const activeRightFeedTab = shallowRef<'solve' | 'public' | 'direct'>('solve');
const upcomingSongCount = shallowRef(0);
const confirmingEndGame = shallowRef(false);
const endGameDialogRef = useTemplateRef<HTMLDialogElement>('endGameDialogRef');

watch(
  [confirmingEndGame, endGameDialogRef, () => host.status.value],
  ([confirming, el, status]) => {
    if (!el) {
      return;
    }
    const shouldShow = confirming && status !== RoomStatus.Finished;
    if (shouldShow && !el.open && typeof el.showModal === 'function') {
      el.showModal();
    } else if (!shouldShow && el.open && typeof el.close === 'function') {
      el.close();
    }
  },
  { immediate: true, flush: 'post' },
);

onBeforeUnmount(() => {
  const el = endGameDialogRef.value;
  if (el?.open && typeof el.close === 'function') {
    el.close();
  }
});

const hostChat = useRoomChat({
  hub: gameHubClient,
  role: 'host',
  getRoomCode: () => host.roomCode.value,
  getHostToken: () => {
    try {
      return host.sessionContext.requireHostToken();
    } catch {
      return null;
    }
  },
  isPublicVisible: () => activeConsoleTab.value === 'console' && activeRightFeedTab.value === 'public',
  isDirectVisible: () => activeConsoleTab.value === 'console' && activeRightFeedTab.value === 'direct',
});

function handleHostChatTabChange(tab: 'solve' | 'public' | 'direct'): void {
  activeRightFeedTab.value = tab;
  if (tab === 'public') {
    hostChat.clearPublicUnread();
  } else if (tab === 'direct') {
    hostChat.clearDirectUnread();
  }
}

function countUpcomingSongs(queue: RoomQueueDto): number {
  let count = 0;
  for (const round of queue.rounds) {
    for (const slot of round.songs) {
      if (slot.status === 'upcoming') {
        count += 1;
      }
    }
  }
  return count;
}

const unsubscribeQueueBadge = gameHubClient.on('RoomQueueUpdated', (nextQueue) => {
  upcomingSongCount.value = countUpcomingSongs(nextQueue);
});

watch(
  () => [host.roomCode.value, host.status.value] as const,
  ([code, status]) => {
    if (!code) {
      activeConsoleTab.value = 'console';
      upcomingSongCount.value = 0;
      hostChat.reset();
    } else {
      void hostChat.loadHistory();
    }
    if (!code || status === RoomStatus.Lobby || status === RoomStatus.Finished) {
      confirmingEndGame.value = false;
    }
  },
);

function handleHeaderEndClick(): void {
  if (host.status.value === RoomStatus.Lobby) {
    void host.handleFinishGame();
    return;
  }
  confirmingEndGame.value = true;
}

async function confirmEndGameNow(): Promise<void> {
  confirmingEndGame.value = false;
  await host.handleFinishGame();
}

watch(
  () => [route.params.roomCode, authStore.initialized, authStore.isAuthenticated],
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

onScopeDispose(() => {
  unsubscribeQueueBadge();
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
  scoringMode: host.scoringMode,
  roomOptions: host.roomOptions,
  activeHostConflict: host.activeHostConflict,
  endSongEarlyEnabled: host.endSongEarlyEnabled,
  autoAdvanceEnabled: host.autoAdvanceEnabled,
  summaryDelaySeconds: host.summaryDelaySeconds,
  scoreboardRevealIntervalMs: host.scoreboardRevealIntervalMs,
  activeConsoleTab,
  confirmingEndGame,
  handleHeaderEndClick,
  confirmEndGameNow,
});
</script>

<template>
  <div class="mx-auto w-full max-w-[68rem] flex flex-col gap-4">
    <section
      v-if="!authStore.initialized"
      class="ms-card p-6 text-center mx-auto my-4 max-w-[34rem]"
    >
      <div class="ms-spinner text-accent mb-3 w-7 h-7" role="status">
        <span class="sr-only">Checking session...</span>
      </div>
      <p class="text-ink-muted mb-0">Verifying your host session...</p>
    </section>

    <section
      v-else-if="!authStore.isAuthenticated"
      class="ms-card p-4 md:p-6 text-center mx-auto my-4 max-w-[36rem]"
    >
      <div class="mb-3 flex justify-center text-accent">
        <Radio :size="48" aria-hidden="true" />
      </div>
      <h1 class="text-2xl font-bold mb-2">Sign In to Host a Room</h1>
      <p class="text-ink-muted mb-4">
        Hosts sign in with Logto to create rooms, stream audio through venue speakers, and recover
        active rounds seamlessly across browser refreshes.
      </p>
      <button
        type="button"
        class="ms-btn ms-btn-lg ms-btn-accent px-4"
        @click="authStore.login(route.fullPath || '/host')"
      >
        <LogIn :size="18" aria-hidden="true" />
        <span>Sign In with Logto</span>
      </button>
    </section>

    <HostSetupPanel
      v-else-if="!host.roomCode.value"
      :auth-display-name="authStore.displayName"
      :error-message="host.errorMessage.value"
      :active-host-conflict="host.activeHostConflict.value"
      :busy-action="host.busyAction.value"
      @create-room="host.createGameRoom"
      @rejoin-room="host.rejoinOrRecoverRoom"
      @open-conflict-room="host.openConflictRoom"
      @replace-conflict-room="host.replaceConflictRoomAndCreate"
      @clear-conflict="host.clearActiveHostConflict"
      @clear-error="host.errorMessage.value = null"
    />

    <template v-else>
      <section class="ms-card p-3.5 md:p-4">
        <div class="flex flex-wrap items-center justify-between gap-3">
          <div class="flex flex-wrap items-center gap-3">
            <div>
              <div class="text-xs uppercase text-ink-muted">Room Code</div>
              <div class="ms-room-code text-accent">{{ host.roomCode.value }}</div>
            </div>
            <div class="hidden sm:block w-px h-8 bg-white/15" aria-hidden="true"></div>
            <div>
              <div class="text-lg font-bold leading-snug">
                <template v-if="host.status.value === RoomStatus.Lobby">
                  {{ host.totalRounds.value }} rounds &times; {{ host.songsPerRound.value }} songs
                </template>
                <template v-else>
                  Round {{ host.gameRoundNumber.value || 1 }} of {{ host.totalRounds.value }}
                  &middot; Song {{ host.songNumber.value || 1 }} of
                  {{ host.effectiveSongsInRound.value }}
                </template>
              </div>
              <div class="text-xs text-ink-muted flex flex-wrap items-center gap-2">
                <span class="inline-flex items-center gap-1.5 text-ink font-medium">
                  <span
                    class="ms-status-dot"
                    :class="
                      host.status.value === RoomStatus.Playing
                        ? 'bg-success'
                        : host.status.value === RoomStatus.Paused
                          ? 'bg-accent'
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
                  <span class="text-ink">{{ host.roundPlaylistName.value }}</span>
                </template>
                <template v-if="host.reconnecting.value">
                  <span>&middot;</span>
                  <span class="text-accent">Reconnecting...</span>
                </template>
              </div>
            </div>
          </div>

          <div class="flex flex-wrap gap-2">
            <button type="button" class="ms-btn ms-btn-sm ms-btn-ghost" @click="host.copyJoinLink">
              {{ host.copiedJoinLink.value ? 'Copied Join Link' : 'Copy Join Link' }}
            </button>
            <button
              v-if="host.status.value !== RoomStatus.Finished"
              type="button"
              class="ms-btn ms-btn-sm ms-btn-outline-danger"
              :disabled="host.busyAction.value"
              @click="handleHeaderEndClick"
            >
              {{ host.status.value === RoomStatus.Lobby ? 'Close Room' : 'End Game' }}
            </button>
          </div>
        </div>

        <dialog
          v-if="confirmingEndGame && host.status.value !== RoomStatus.Finished"
          ref="endGameDialogRef"
          role="alertdialog"
          aria-labelledby="host-end-game-confirm-title"
          aria-describedby="host-end-game-confirm-desc"
          class="ms-card ms-confirm-dialog border-danger/50 p-5 shadow-2xl"
          @cancel.prevent="confirmingEndGame = false"
        >
          <div class="flex flex-col gap-4">
            <div>
              <h1 id="host-end-game-confirm-title" class="text-lg font-bold text-danger mb-1">
                End this game early?
              </h1>
              <p id="host-end-game-confirm-desc" class="text-xs text-ink-muted mb-0">
                Connected players and Stage will move to Final Standings immediately.
              </p>
            </div>
            <div class="flex justify-end gap-2 flex-wrap">
              <button
                type="button"
                autofocus
                class="ms-btn ms-btn-sm ms-btn-ghost"
                :disabled="host.busyAction.value"
                @click="confirmingEndGame = false"
              >
                Keep Playing
              </button>
              <button
                type="button"
                class="ms-btn ms-btn-sm ms-btn-danger"
                :disabled="host.busyAction.value"
                @click="confirmEndGameNow"
              >
                Confirm End Game
              </button>
            </div>
          </div>
        </dialog>

        <div v-if="host.errorMessage.value" class="ms-alert ms-alert-danger py-2 text-xs mt-3 mb-0 flex items-center gap-2">
          <AlertTriangle :size="15" class="shrink-0" aria-hidden="true" />
          <span>{{ host.errorMessage.value }}</span>
        </div>
        <div
          v-if="host.audioErrorMessage.value"
          class="ms-alert ms-alert-warning py-2 text-xs mt-3 mb-0 flex justify-between items-center gap-2 flex-wrap"
        >
          <span class="inline-flex items-center gap-2">
            <VolumeX :size="15" class="shrink-0" aria-hidden="true" />
            <span>{{ host.audioErrorMessage.value }}</span>
          </span>
          <button
            v-if="host.needsAudioResume.value"
            type="button"
            class="ms-btn ms-btn-sm ms-btn-accent"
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
          class="ms-alert ms-alert-warning py-3 mt-3 mb-0 flex flex-wrap items-center justify-between gap-2"
        >
          <div>
            <strong class="inline-flex items-center gap-1.5">
              <Volume2 :size="16" aria-hidden="true" />
              <span>Host audio playback requires a click.</span>
            </strong>
            <div class="text-xs">
              The round timer is paused for all players until speaker playback begins.
            </div>
          </div>
          <button
            type="button"
            class="ms-btn ms-btn-accent"
            :disabled="host.busyAction.value"
            @click="host.handleResumeAudioClick"
          >
            <Play :size="16" aria-hidden="true" />
            <span>Click to Resume Audio</span>
          </button>
        </div>
      </section>

      <HostStageControlsBar />

      <!-- Console / Song Queue View Switcher -->
      <div class="flex items-center justify-between flex-wrap gap-2">
        <div
          class="ms-tab-bar ms-tabs-scroll"
          role="tablist"
          aria-label="Host Console Sections"
          @keydown="handleConsoleTabKeydown"
        >
          <button
            type="button"
            role="tab"
            class="ms-tab-btn shrink-0"
            :class="{ 'ms-tab-btn--active': activeConsoleTab === 'console' }"
            :aria-selected="activeConsoleTab === 'console'"
            :tabindex="activeConsoleTab === 'console' ? 0 : -1"
            @click="activeConsoleTab = 'console'"
          >
            {{ host.status.value === RoomStatus.Lobby ? 'Lobby' : 'Live Console' }}
          </button>
          <button
            type="button"
            role="tab"
            class="ms-tab-btn shrink-0"
            :class="{ 'ms-tab-btn--active': activeConsoleTab === 'queue' }"
            :aria-selected="activeConsoleTab === 'queue'"
            :tabindex="activeConsoleTab === 'queue' ? 0 : -1"
            @click="activeConsoleTab = 'queue'"
          >
            Song Queue
            <span v-if="upcomingSongCount > 0" class="text-ink-muted ml-1 font-mono">
              ({{ upcomingSongCount }})
            </span>
          </button>
          <button
            type="button"
            role="tab"
            class="ms-tab-btn shrink-0"
            :class="{ 'ms-tab-btn--active': activeConsoleTab === 'players' }"
            :aria-selected="activeConsoleTab === 'players'"
            :tabindex="activeConsoleTab === 'players' ? 0 : -1"
            @click="activeConsoleTab = 'players'"
          >
            Players
            <span class="text-ink-muted ml-1 font-mono">
              ({{ host.activePlayerCount.value }})
            </span>
          </button>
          <button
            type="button"
            role="tab"
            class="ms-tab-btn shrink-0 inline-flex items-center gap-1.5"
            :class="{ 'ms-tab-btn--active': activeConsoleTab === 'settings' }"
            :aria-selected="activeConsoleTab === 'settings'"
            :tabindex="activeConsoleTab === 'settings' ? 0 : -1"
            @click="activeConsoleTab = 'settings'"
          >
            <Sliders :size="14" aria-hidden="true" />
            <span>Settings</span>
          </button>
          <button
            type="button"
            role="tab"
            class="ms-tab-btn shrink-0 inline-flex items-center gap-1.5"
            :class="{ 'ms-tab-btn--active': activeConsoleTab === 'rules' }"
            :aria-selected="activeConsoleTab === 'rules'"
            :tabindex="activeConsoleTab === 'rules' ? 0 : -1"
            @click="activeConsoleTab = 'rules'"
          >
            <SlidersVertical :size="14" aria-hidden="true" />
            <span>Game Rules</span>
            <Lock
              v-if="host.status.value !== RoomStatus.Lobby"
              :size="13"
              class="text-ink-muted shrink-0"
              aria-label="Locked"
            />
          </button>
        </div>
      </div>

      <HostGameRulesPanel
        v-if="activeConsoleTab === 'rules'"
        :model-value="host.roomOptions.value"
        :locked="host.status.value !== RoomStatus.Lobby"
        :busy="host.busyAction.value"
        :show-save-button="true"
        @save="host.sessionContext.options.updateRoomOptions"
      />

      <HostQueueEditorPanel
        v-else-if="activeConsoleTab === 'queue'"
        :raffles-enabled="host.roomOptions.value?.raffles?.enabled !== false"
        :default-song-duration-seconds="host.roomOptions.value?.pacing?.songDurationSeconds ?? 60"
        @update-theme-config="host.handleUpdateRoundThemeConfig"
        @update-song-duration="host.handleUpdateRoundSongDuration"
      />

      <HostModerationPanel
        v-else-if="activeConsoleTab === 'players'"
        :teams-mode="host.matchSettings.value.competitionFormat === CompetitionFormat.Teams"
        :teams="host.teams.value"
        :muted-chat-player-ids="hostChat.mutedPlayerIds.value"
        @toggle-chat-mute="(playerId, isMuted) => hostChat.setPlayerChatMute(playerId, isMuted)"
      />

      <HostSettingsPanel
        v-else-if="activeConsoleTab === 'settings'"
        :match-settings="host.matchSettings.value"
        @update-match-settings="host.handleUpdateMatchSettings"
      />

      <HostLobbyPanel v-else-if="host.status.value === RoomStatus.Lobby" />

      <template v-else>
        <HostAdminMonitorPanel
          :public-chat-messages="hostChat.publicMessages.value"
          :direct-chat-messages="hostChat.directMessages.value"
          :muted-chat-player-ids="hostChat.mutedPlayerIds.value"
          :unread-public-chat-count="hostChat.unreadPublicCount.value"
          :unread-direct-chat-count="hostChat.unreadDirectCount.value"
          :chat-sending="hostChat.sending.value"
          @send-chat-announcement="(text) => hostChat.sendHostMessage(text)"
          @send-chat-reply="(text, recipientPlayerId, replyToMessageId) => hostChat.sendHostMessage(text, recipientPlayerId, replyToMessageId)"
          @resolve-chat-message="(messageId, isResolved) => hostChat.resolveDirectMessage(messageId, isResolved)"
          @toggle-chat-mute="(playerId, isMuted) => hostChat.setPlayerChatMute(playerId, isMuted)"
          @chat-tab-change="handleHostChatTabChange"
        />
        <HostThemeGuessesPanel
          v-if="host.roundTheme.value?.isThemeRound"
          class="mt-3"
          :guesses="host.themeGuesses.value"
          :theme-state="host.roundTheme.value"
          :busy="host.themeBusy.value"
          @select-winner="host.handleSelectThemeWinner"
          @unselect-winner="host.handleUnselectThemeWinner"
        />
      </template>
    </template>
  </div>
</template>

<style scoped>
.ms-confirm-dialog {
  width: min(26rem, calc(100dvw - 2rem));
  margin: auto;
  color: var(--color-ink);
}

.ms-confirm-dialog:not([open]) {
  display: none;
}

.ms-confirm-dialog::backdrop {
  background-color: rgb(8 7 12 / 0.78);
  backdrop-filter: blur(4px);
}
</style>
