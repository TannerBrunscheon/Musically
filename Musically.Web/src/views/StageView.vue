<script setup lang="ts">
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
  <div class="ms-stage-shell mx-auto w-100 d-flex flex-column gap-4">
    <!-- Connecting / Error / Revoked State -->
    <section
      v-if="stage.connecting.value && !stage.connected.value"
      class="ms-card p-5 text-center mx-auto my-auto"
      style="max-width: 38rem"
    >
      <div class="spinner-border text-warning mb-3" role="status">
        <span class="visually-hidden">Connecting Stage Display...</span>
      </div>
      <h1 class="h4 fw-bold mb-2">Connecting Stage Display...</h1>
      <p class="text-secondary mb-0">Waiting for room state over SignalR.</p>
    </section>

    <section
      v-else-if="stage.revoked.value || stage.errorMessage.value"
      class="ms-card p-5 text-center mx-auto my-auto"
      style="max-width: 42rem"
    >
      <div class="mb-3">
        <i
          class="bi display-4"
          :class="stage.revoked.value ? 'bi-shield-exclamation text-warning' : 'bi-display text-danger'"
        ></i>
      </div>
      <h1 class="h3 fw-bold mb-2">
        {{ stage.revoked.value ? 'Stage Display Link Revoked' : 'Stage Display Unavailable' }}
      </h1>
      <p class="text-secondary mb-0">{{ stage.errorMessage.value }}</p>
    </section>

    <!-- Live Read-Only Stage Display -->
    <template v-else-if="stage.roomCode.value">
      <header class="ms-card px-4 py-3 ms-stage-header">
        <div class="d-flex align-items-center gap-3 flex-wrap">
          <div class="d-flex align-items-center gap-2 fw-bold fs-5">
            <i class="bi bi-music-note-beamed text-warning"></i>
            <span>Musically</span>
          </div>
          <div class="vr d-none d-sm-block"></div>
          <div>
            <span class="small text-uppercase text-secondary me-2">Room</span>
            <span class="ms-room-code text-warning fs-3">{{ stage.roomCode.value }}</span>
          </div>
        </div>

        <div
          v-if="stage.eventTitle.value || stage.leagueName.value"
          class="text-center px-2 ms-stage-header-center"
          data-testid="stage-header-center"
        >
          <div
            v-if="stage.eventTitle.value"
            class="fs-4 fw-bold text-light lh-sm"
            data-testid="stage-event-title"
          >
            {{ stage.eventTitle.value }}
          </div>
          <div
            v-if="stage.leagueName.value"
            :class="stage.eventTitle.value ? 'small text-warning fw-semibold' : 'fs-4 fw-bold text-light lh-sm'"
            data-testid="stage-league-name"
          >
            {{ stage.leagueName.value }}
          </div>
        </div>
        <div v-else class="d-none d-lg-block"></div>

        <div class="d-flex align-items-center gap-3 flex-wrap text-secondary justify-content-lg-end">
          <span v-if="stage.status.value !== RoomStatus.Lobby" class="fs-5 fw-semibold text-light">
            Round {{ stage.gameRoundNumber.value || 1 }} / {{ stage.totalRounds.value }} &middot;
            Song {{ stage.songNumber.value || 1 }} / {{ stage.effectiveSongsInRound.value }}
          </span>
          <span v-if="stage.roundPlaylistName.value" class="fs-6 text-light">
            &middot; {{ stage.roundPlaylistName.value }}
          </span>
          <span class="fs-6">{{ stage.activePlayerCount.value }} players</span>
          <span v-if="stage.reconnecting.value" class="text-warning small">Reconnecting...</span>
        </div>
      </header>

      <div
        v-if="stage.roundTheme.value?.isThemeRound && (stage.roundTheme.value.revealedThemeAnswer || stage.roundTheme.value.hasAnyWinner)"
        class="ms-card px-4 py-2 text-center fw-bold fs-5"
        :class="
          stage.roundTheme.value.revealedThemeAnswer
            ? 'border-warning text-warning'
            : 'border-success text-success'
        "
        data-testid="stage-theme-banner"
      >
        <i class="bi bi-question-diamond-fill me-2"></i>
        {{ stage.roundTheme.value.revealedThemeAnswer ? `Round Theme: ${stage.roundTheme.value.revealedThemeAnswer}` : 'Theme Solved!' }}
      </div>

      <!-- LOBBY: Room Code + QR + Auto-Scrolling Paginated Roster -->
      <div v-if="stage.status.value === RoomStatus.Lobby" class="row g-4 flex-grow-1">
        <div class="col-12 col-lg-5">
          <section class="ms-card p-4 p-md-5 text-center h-100 d-flex flex-column justify-content-center align-items-center gap-3">
            <div class="small text-uppercase text-secondary fw-semibold">
              {{ stage.eventTitle.value || 'Join the Game' }}
            </div>
            <div class="ms-stage-room-code text-warning fw-bold">{{ stage.roomCode.value }}</div>
            <div v-if="qrCodeDataUrl" class="ms-qr-frame">
              <img
                :src="qrCodeDataUrl"
                :alt="`QR code to join room ${stage.roomCode.value}`"
                width="260"
                height="260"
              />
            </div>
            <div class="fs-6 text-info text-break">{{ stage.joinUrl.value }}</div>
            <p class="text-secondary small mb-0">
              Scan the QR code or visit <code>/play/{{ stage.roomCode.value }}</code> on your phone.
            </p>
          </section>
        </div>

        <div class="col-12 col-lg-7">
          <section class="ms-card p-4 p-md-5 h-100">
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
        class="ms-card p-4 p-md-5 my-auto"
      >
        <div class="d-flex justify-content-between align-items-center mb-3">
          <span class="text-uppercase text-secondary fw-semibold">
            <i class="bi bi-music-note-list me-2 text-info"></i>Guess the Song Title &amp; Artist
          </span>
          <span class="display-6 fw-bold font-monospace text-warning">
            {{ formatDurationMs(stage.timeRemainingMs.value) }}
          </span>
        </div>

        <div class="progress bg-dark mb-4" style="height: 0.75rem">
          <div
            class="progress-bar"
            :class="stage.status.value === RoomStatus.Paused ? 'bg-warning' : 'bg-info'"
            role="progressbar"
            :style="{ width: `${stage.progressPercent.value}%` }"
            :aria-valuenow="stage.progressPercent.value"
            aria-valuemin="0"
            aria-valuemax="100"
          ></div>
        </div>

        <div v-if="stage.status.value === RoomStatus.Buffering" class="text-center py-5 text-secondary">
          <div class="spinner-border text-warning mb-3" role="status"></div>
          <div class="fs-5">Get ready &mdash; loading next track...</div>
        </div>

        <template v-else>
          <div v-if="stage.status.value === RoomStatus.Paused" class="alert alert-warning text-center fs-5 mb-4">
            <i class="bi bi-pause-circle-fill me-2"></i>Paused &mdash; waiting for host audio to resume
          </div>

          <div class="d-flex flex-column gap-4">
            <div v-if="stage.currentTitleMask.value.trim().length > 0">
              <div class="text-uppercase text-secondary fw-semibold mb-2">
                <i class="bi bi-music-note me-1"></i>Song Title
              </div>
              <RevealBoard
                :mask="stage.currentTitleMask.value"
                label="Stage song title reveal board"
                :is-paused="stage.status.value === RoomStatus.Paused"
              />
            </div>

            <div v-if="stage.currentArtistMask.value.trim().length > 0">
              <div class="text-uppercase text-secondary fw-semibold mb-2">
                <i class="bi bi-person-fill me-1"></i>Artist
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
        class="row g-4"
      >
        <div class="col-12 col-lg-5 d-flex flex-column gap-4">
          <section
            class="ms-card p-4"
            :class="stage.status.value === RoomStatus.RoundSummary ? 'border-warning' : ''"
            :data-testid="
              stage.status.value === RoomStatus.RoundSummary
                ? 'stage-round-summary-banner'
                : 'stage-song-summary-banner'
            "
          >
            <div class="mb-2">
              <span
                class="small text-uppercase fw-semibold"
                :class="stage.status.value === RoomStatus.RoundSummary ? 'text-warning' : 'text-info'"
              >
                {{
                  stage.status.value === RoomStatus.SongSummary
                    ? `Song ${stage.songNumber.value || 1} Answer`
                    : `Round ${stage.gameRoundNumber.value || stage.roundNumber.value} Complete`
                }}
              </span>
            </div>
            <div class="d-flex align-items-center gap-3">
              <img
                v-if="stage.roundSummary.value?.albumArtUrl"
                :src="stage.roundSummary.value.albumArtUrl"
                :alt="stage.roundSummary.value.title"
                class="ms-album-art"
              />
              <div v-else class="ms-album-placeholder">
                <i class="bi bi-music-note-beamed fs-2 text-warning"></i>
              </div>
              <div class="min-w-0">
                <h2 class="h3 fw-bold mb-1 text-truncate">
                  {{ stage.roundSummary.value?.title || 'Track Complete' }}
                </h2>
                <div class="fs-5 text-secondary text-truncate">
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
            class="ms-card p-4 flex-grow-1"
          >
            <LeaderboardPanel
              :players="stage.primaryBoardPlayers.value"
              :title="stage.primaryBoardTitle.value"
              :max-entries="Math.max(15, stage.primaryBoardPlayers.value.length)"
              show-last-song-points
            />
          </section>
        </div>

        <div class="col-12 col-lg-7">
          <section
            v-if="
              stage.status.value === RoomStatus.SongSummary &&
              stage.hideLiveScoresUntilSummary.value
            "
            class="ms-card p-5 h-100 d-flex flex-column justify-content-center align-items-center text-center text-secondary"
            data-testid="stage-hidden-standings-notice"
          >
            <i class="bi bi-eye-slash display-5 mb-3 text-warning"></i>
            <h3 class="h4 fw-bold text-light mb-2">Standings Hidden</h3>
            <p class="mb-0">Scores will be revealed at the end of this round.</p>
          </section>
          <section v-else class="ms-card p-4 h-100">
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
        class="ms-card border-warning p-4 p-md-5 d-flex flex-column gap-4"
        data-testid="stage-finished-screen"
      >
        <div class="text-center">
          <div class="small text-uppercase text-warning fw-semibold mb-1">
            Game Ended
          </div>
          <h1 class="display-6 fw-bold mb-0">
            Final Standings ({{ stage.totalRounds.value }} Round{{
              stage.totalRounds.value === 1 ? '' : 's'
            }})
          </h1>
        </div>

        <div class="ms-subcard p-3 mx-auto w-100" style="max-width: 64rem">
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
  min-height: calc(100vh - 2rem);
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
