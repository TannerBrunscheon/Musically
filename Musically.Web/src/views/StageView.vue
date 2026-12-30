<script setup lang="ts">
import {
  EyeOff,
  HelpCircle,
  ListMusic,
  Monitor,
  Music,
  PauseCircle,
  ShieldAlert,
  User,
} from '@lucide/vue';
import QRCode from 'qrcode';
import { onMounted, shallowRef, watch } from 'vue';
import { useRoute } from 'vue-router';
import ChunkedLeaderboardReveal from '@/components/ChunkedLeaderboardReveal.vue';
import StageJoinQrOverlay from '@/components/stage/StageJoinQrOverlay.vue';
import StageRaffleDrawOverlay from '@/components/stage/StageRaffleDrawOverlay.vue';
import LeaderboardPanel from '@/components/LeaderboardPanel.vue';
import PaginatedLobbyRoster from '@/components/PaginatedLobbyRoster.vue';
import RevealBoard from '@/components/RevealBoard.vue';
import { STAGE_LOBBY_PAGE_SIZE, useStageDisplay } from '@/composables/useStageDisplay';
import { RoomStatus } from '@/types/game';
import { formatDurationMs } from '@/utils/maskUtils';

const route = useRoute();
const stage = useStageDisplay(route);
const qrCodeDataUrl = shallowRef<string | null>(null);

watch(
  stage.joinUrl,
  async (url, _prev, onCleanup) => {
    let stale = false;
    onCleanup(() => {
      stale = true;
    });

    if (!url || typeof window === 'undefined') {
      qrCodeDataUrl.value = null;
      return;
    }

    try {
      const rendered = await QRCode.toDataURL(url, {
        width: 260,
        margin: 1,
        color: { dark: '#0f111a', light: '#ffffff' },
      });
      if (!stale) {
        qrCodeDataUrl.value = rendered;
      }
    } catch {
      if (!stale) {
        qrCodeDataUrl.value = null;
      }
    }
  },
  { immediate: true },
);

watch(
  () => [route.params.roomCode, route.query.dt],
  () => {
    void stage.connectFromRoute();
  },
);

onMounted(() => {
  stage.registerHubListeners();
  void stage.connectFromRoute();
});

defineExpose({
  roomCode: stage.roomCode,
  connected: stage.connected,
  revoked: stage.revoked,
  status: stage.status,
  scoreboardRevealed: stage.scoreboardRevealed,
  revealedStepIndex: stage.revealedStepIndex,
  totalRevealSteps: stage.totalRevealSteps,
  showJoinQrOverlay: stage.showJoinQrOverlay,
  scoreboardRevealIntervalMs: stage.scoreboardRevealIntervalMs,
  currentTitleMask: stage.currentTitleMask,
  currentArtistMask: stage.currentArtistMask,
  lobbyPlayersPage: stage.lobbyPlayersPage,
  fullScoreboards: stage.fullScoreboards,
});
</script>

<template>
  <div class="ms-stage-shell mx-auto w-full flex flex-col gap-4">
    <!-- Connecting / Error / Revoked State -->
    <section
      v-if="stage.connecting.value && !stage.connected.value"
      class="ms-card p-8 text-center mx-auto my-auto max-w-xl"
    >
      <div class="ms-spinner text-accent mb-3 w-8 h-8" role="status">
        <span class="sr-only">Connecting Stage Display...</span>
      </div>
      <h1 class="text-2xl font-bold mb-2">Connecting Stage Display...</h1>
      <p class="text-ink-muted mb-0">Waiting for room state over SignalR.</p>
    </section>

    <section
      v-else-if="stage.revoked.value || stage.errorMessage.value"
      class="ms-card p-8 text-center mx-auto my-auto max-w-2xl"
    >
      <div class="mb-3 flex justify-center">
        <ShieldAlert v-if="stage.revoked.value" :size="48" class="text-accent" aria-hidden="true" />
        <Monitor v-else :size="48" class="text-danger" aria-hidden="true" />
      </div>
      <h1 class="text-3xl font-bold mb-2">
        {{ stage.revoked.value ? 'Stage Display Link Revoked' : 'Stage Display Unavailable' }}
      </h1>
      <p class="text-ink-muted mb-0">{{ stage.errorMessage.value }}</p>
    </section>

    <!-- Live Read-Only Stage Display -->
    <template v-else-if="stage.roomCode.value">
      <header class="ms-card px-4 py-3 ms-stage-header">
        <div class="flex items-center gap-3 flex-wrap">
          <div class="flex items-center gap-2 font-bold text-xl">
            <Music :size="22" class="text-accent" aria-hidden="true" />
            <span>Musically</span>
          </div>
          <div class="hidden sm:block w-px h-6 bg-white/20" aria-hidden="true"></div>
          <div class="flex items-baseline gap-2">
            <span class="text-xs uppercase text-ink-muted">Room</span>
            <span class="ms-room-code text-accent text-3xl">{{ stage.roomCode.value }}</span>
          </div>
        </div>

        <div
          v-if="stage.eventTitle.value || stage.leagueName.value"
          class="text-center px-2 ms-stage-header-center"
          data-testid="stage-header-center"
        >
          <div
            v-if="stage.eventTitle.value"
            class="text-2xl font-bold text-ink leading-tight"
            data-testid="stage-event-title"
          >
            {{ stage.eventTitle.value }}
          </div>
          <div
            v-if="stage.leagueName.value"
            :class="stage.eventTitle.value ? 'text-xs text-accent font-semibold' : 'text-2xl font-bold text-ink leading-tight'"
            data-testid="stage-league-name"
          >
            {{ stage.leagueName.value }}
          </div>
        </div>
        <div v-else class="hidden lg:block"></div>

        <div class="flex items-center gap-3 flex-wrap text-ink-muted lg:justify-end">
          <span v-if="stage.status.value !== RoomStatus.Lobby" class="text-lg font-semibold text-ink">
            Round {{ stage.gameRoundNumber.value || 1 }} / {{ stage.totalRounds.value }} &middot;
            Song {{ stage.songNumber.value || 1 }} / {{ stage.effectiveSongsInRound.value }}
          </span>
          <span v-if="stage.roundPlaylistName.value" class="text-base text-ink">
            &middot; {{ stage.roundPlaylistName.value }}
          </span>
          <span class="text-base">{{ stage.activePlayerCount.value }} players</span>
          <span v-if="stage.reconnecting.value" class="text-accent text-xs">Reconnecting...</span>
        </div>
      </header>

      <div
        v-if="stage.roundTheme.value?.isThemeRound && (stage.roundTheme.value.revealedThemeAnswer || stage.roundTheme.value.hasAnyWinner)"
        class="ms-card px-4 py-2 text-center font-bold text-lg flex items-center justify-center gap-2"
        :class="
          stage.roundTheme.value.revealedThemeAnswer
            ? 'border-accent text-accent'
            : 'border-success text-success'
        "
        data-testid="stage-theme-banner"
      >
        <HelpCircle :size="20" aria-hidden="true" />
        <span>
          {{ stage.roundTheme.value.revealedThemeAnswer ? `Round Theme: ${stage.roundTheme.value.revealedThemeAnswer}` : 'Theme Solved!' }}
        </span>
      </div>

      <!-- LOBBY: Room Code + QR + Auto-Scrolling Paginated Roster -->
      <div v-if="stage.status.value === RoomStatus.Lobby" class="grid grid-cols-1 lg:grid-cols-12 gap-4 flex-1">
        <div class="lg:col-span-5">
          <section class="ms-card p-6 md:p-8 text-center h-full flex flex-col justify-center items-center gap-3">
            <div class="text-xs uppercase text-ink-muted font-semibold">
              {{ stage.eventTitle.value || 'Join the Game' }}
            </div>
            <div class="ms-stage-room-code text-accent font-bold">{{ stage.roomCode.value }}</div>
            <div v-if="qrCodeDataUrl" class="ms-qr-frame">
              <img
                :src="qrCodeDataUrl"
                :alt="`QR code to join room ${stage.roomCode.value}`"
                width="260"
                height="260"
              />
            </div>
            <div class="text-base text-info break-all">{{ stage.joinUrl.value }}</div>
            <p class="text-ink-muted text-xs mb-0">
              Scan the QR code or visit <code class="text-accent font-mono">/play/{{ stage.roomCode.value }}</code> on your phone.
            </p>
          </section>
        </div>

        <div class="lg:col-span-7">
          <section class="ms-card p-6 md:p-8 h-full">
            <PaginatedLobbyRoster
              :players="stage.lobbyPlayersPage.value"
              :total-count="stage.activePlayerCount.value"
              :page="stage.lobbyPage.value"
              :total-pages="stage.lobbyTotalPages.value"
              :page-size="STAGE_LOBBY_PAGE_SIZE"
              :teams-mode="stage.teamsMode.value"
              :teams="stage.teams.value"
              :show-team-members="stage.showTeamMembersOnStage.value"
              empty-text="Waiting for players to scan the QR code or enter the room code..."
              @update:page="stage.loadLobbyPlayersPage"
            />
          </section>
        </div>
      </div>

      <!-- ACTIVE PLAY: Clean Letter Reveal Game Board (Zero Standings / Zero Solve Feed) -->
      <section
        v-else-if="
          stage.status.value === RoomStatus.Buffering ||
          stage.status.value === RoomStatus.Playing ||
          stage.status.value === RoomStatus.Paused
        "
        class="ms-card p-6 md:p-8 my-auto"
      >
        <div class="flex justify-between items-center mb-3 gap-3">
          <span class="uppercase text-ink-muted font-semibold inline-flex items-center gap-2 text-sm">
            <ListMusic :size="18" class="text-info" aria-hidden="true" />
            <span>Guess the Song Title &amp; Artist</span>
          </span>
          <span class="text-3xl sm:text-4xl font-bold font-mono text-accent">
            {{ formatDurationMs(stage.timeRemainingMs.value) }}
          </span>
        </div>

        <progress
          class="ms-song-progress ms-song-progress--stage mb-4"
          :class="{ 'ms-song-progress--paused': stage.status.value === RoomStatus.Paused }"
          :value="stage.progressPercent.value"
          max="100"
          aria-label="Song progress"
        ></progress>

        <div v-if="stage.status.value === RoomStatus.Buffering" class="text-center py-10 text-ink-muted">
          <div class="ms-spinner text-accent mb-3 w-8 h-8" role="status"></div>
          <div class="text-xl">Get ready &mdash; loading next track...</div>
        </div>

        <template v-else>
          <div
            v-if="stage.status.value === RoomStatus.Paused"
            class="ms-alert ms-alert-warning text-center text-lg mb-4 flex items-center justify-center gap-2"
          >
            <PauseCircle :size="20" aria-hidden="true" />
            <span>Paused &mdash; waiting for host audio to resume</span>
          </div>

          <div class="flex flex-col gap-4">
            <div v-if="stage.currentTitleMask.value.trim().length > 0">
              <div class="uppercase text-ink-muted font-semibold mb-2 text-sm inline-flex items-center gap-1.5">
                <Music :size="15" aria-hidden="true" />
                <span>Song Title</span>
              </div>
              <RevealBoard
                :mask="stage.currentTitleMask.value"
                label="Stage song title reveal board"
                :is-paused="stage.status.value === RoomStatus.Paused"
              />
            </div>

            <div v-if="stage.currentArtistMask.value.trim().length > 0">
              <div class="uppercase text-ink-muted font-semibold mb-2 text-sm inline-flex items-center gap-1.5">
                <User :size="15" aria-hidden="true" />
                <span>Artist</span>
              </div>
              <RevealBoard
                :mask="stage.currentArtistMask.value"
                label="Stage artist reveal board"
                :is-paused="stage.status.value === RoomStatus.Paused"
              />
            </div>
          </div>
        </template>
      </section>

      <!-- SONG SUMMARY / ROUND SUMMARY: Answer Reveal + Dual Bottom-Up Chunked Scoreboards -->
      <div
        v-else-if="
          stage.status.value === RoomStatus.SongSummary ||
          stage.status.value === RoomStatus.RoundSummary
        "
        class="grid grid-cols-1 lg:grid-cols-12 gap-4"
      >
        <div class="lg:col-span-5 flex flex-col gap-4">
          <section
            class="ms-card p-4"
            :class="stage.status.value === RoomStatus.RoundSummary ? 'border-accent' : ''"
            :data-testid="
              stage.status.value === RoomStatus.RoundSummary
                ? 'stage-round-summary-banner'
                : 'stage-song-summary-banner'
            "
          >
            <div class="mb-2">
              <span
                class="text-xs uppercase font-semibold"
                :class="stage.status.value === RoomStatus.RoundSummary ? 'text-accent' : 'text-info'"
              >
                {{
                  stage.status.value === RoomStatus.SongSummary
                    ? `Song ${stage.songNumber.value || 1} Answer`
                    : `Round ${stage.gameRoundNumber.value || stage.roundNumber.value} Complete`
                }}
              </span>
            </div>
            <div class="flex items-center gap-3">
              <img
                v-if="stage.roundSummary.value?.albumArtUrl"
                :src="stage.roundSummary.value.albumArtUrl"
                :alt="stage.roundSummary.value.title"
                class="ms-album-art"
              />
              <div v-else class="ms-album-placeholder">
                <Music :size="32" class="text-accent" aria-hidden="true" />
              </div>
              <div class="min-w-0">
                <h2 class="text-2xl font-bold mb-1">
                  {{ stage.roundSummary.value?.title || 'Track Complete' }}
                </h2>
                <div class="text-lg text-ink-muted">
                  {{ stage.roundSummary.value?.artist || '' }}
                </div>
              </div>
            </div>
          </section>

          <section
            v-if="
              !(
                stage.status.value === RoomStatus.SongSummary &&
                stage.hideLiveScoresUntilSummary.value
              )
            "
            class="ms-card p-4 flex-1"
          >
            <LeaderboardPanel
              :players="stage.primaryBoardPlayers.value"
              :title="stage.primaryBoardTitle.value"
              :max-entries="Math.max(15, stage.primaryBoardPlayers.value.length)"
              show-last-song-points
            />
          </section>
        </div>

        <div class="lg:col-span-7">
          <section
            v-if="
              stage.status.value === RoomStatus.SongSummary &&
              stage.hideLiveScoresUntilSummary.value
            "
            class="ms-card p-8 h-full flex flex-col justify-center items-center text-center text-ink-muted"
            data-testid="stage-hidden-standings-notice"
          >
            <EyeOff :size="44" class="mb-3 text-accent" aria-hidden="true" />
            <h3 class="text-2xl font-bold text-ink mb-2">Standings Hidden</h3>
            <p class="mb-0">Scores will be revealed at the end of this round.</p>
          </section>
          <section v-else class="ms-card p-4 h-full">
            <ChunkedLeaderboardReveal
              :key="`summary-${stage.gameRoundNumber.value}-${stage.songNumber.value}-${stage.status.value}`"
              :players="stage.secondaryBoardPlayers.value"
              :title="stage.secondaryBoardTitle.value"
              :revealed-step-index="stage.revealedStepIndex.value"
              :immediate="stage.scoreboardRevealed.value || stage.scoreboardRevealIntervalMs.value === 0"
              :auto-paginate-after-complete="true"
              :show-team-members="stage.showTeamMembersOnStage.value"
              show-podium
            />
          </section>
        </div>
      </div>

      <!-- FINISHED: Overall Game Final Standings (2-1-3 Podium + Chunked Leaderboard) -->
      <section
        v-else-if="stage.status.value === RoomStatus.Finished"
        class="ms-card border-accent p-6 md:p-8 flex flex-col gap-4"
        data-testid="stage-finished-screen"
      >
        <div class="text-center">
          <div class="text-xs uppercase text-accent font-semibold mb-1">
            Game Ended
          </div>
          <h1 class="text-3xl sm:text-4xl font-bold mb-0">
            Final Standings ({{ stage.totalRounds.value }} Round{{
              stage.totalRounds.value === 1 ? '' : 's'
            }})
          </h1>
        </div>

        <div class="ms-subcard p-4 mx-auto w-full max-w-5xl">
          <ChunkedLeaderboardReveal
            :key="`finished-${stage.totalRounds.value}`"
            :players="stage.secondaryBoardPlayers.value"
            :title="stage.secondaryBoardTitle.value"
            :revealed-step-index="stage.revealedStepIndex.value"
            :immediate="stage.scoreboardRevealed.value || stage.scoreboardRevealIntervalMs.value === 0"
            :auto-paginate-after-complete="true"
            :show-team-members="stage.showTeamMembersOnStage.value"
            show-podium
            empty-text="No players scored in this game."
          />
        </div>
      </section>
    </template>

    <StageJoinQrOverlay
      v-if="stage.showJoinQrOverlay.value && stage.roomCode.value"
      :room-code="stage.roomCode.value"
      :join-url="stage.joinUrl.value"
    />
    <StageRaffleDrawOverlay :draw="stage.activeRaffleDraw.value" />
  </div>
</template>

<style scoped>
.ms-stage-shell {
  max-width: 90rem;
  min-height: calc(100dvh - 2rem);
}

.ms-stage-header {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: 1rem;
}

@media (min-width: 992px) {
  .ms-stage-header {
    display: grid;
    grid-template-columns: 1fr auto 1fr;
    align-items: center;
  }
}

.ms-stage-room-code {
  font-size: clamp(2.5rem, 6vw, 4.5rem);
  letter-spacing: 0.25rem;
  line-height: 1;
}
</style>
