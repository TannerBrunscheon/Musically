<script setup lang="ts">
import { EyeOff, HelpCircle, Monitor, Music, PauseCircle, ShieldAlert } from '@lucide/vue';
import QRCode from 'qrcode';
import { computed, onMounted, shallowRef, watch } from 'vue';
import { useRoute } from 'vue-router';
import ChunkedLeaderboardReveal from '@/components/ChunkedLeaderboardReveal.vue';
import LeaderboardPanel from '@/components/LeaderboardPanel.vue';
import PaginatedLobbyRoster from '@/components/PaginatedLobbyRoster.vue';
import RevealBoard from '@/components/RevealBoard.vue';
import StageJoinQrOverlay from '@/components/stage/StageJoinQrOverlay.vue';
import StageRaffleDrawOverlay from '@/components/stage/StageRaffleDrawOverlay.vue';
import { STAGE_LOBBY_PAGE_SIZE, useStageDisplay } from '@/composables/useStageDisplay';
import { RoomStatus } from '@/types/game';
import { formatDurationMs } from '@/utils/maskUtils';
import {
  computeBeatMeterState,
  computeSharedStageCols,
  STAGE_BEAT_METER_BLOCKS,
} from '@/utils/stageBoardLayout';

const route = useRoute();
const stage = useStageDisplay(route);
const qrCodeDataUrl = shallowRef<string | null>(null);
const beatMeterIndices = Array.from({ length: STAGE_BEAT_METER_BLOCKS }, (_, i) => i);

const isActivePlay = computed(
  () =>
    stage.status.value === RoomStatus.Buffering ||
    stage.status.value === RoomStatus.Playing ||
    stage.status.value === RoomStatus.Paused,
);

const stageLayout = computed(() =>
  computeSharedStageCols(stage.currentTitleMask.value, stage.currentArtistMask.value),
);

const stageTotalRows = computed(() =>
  Math.max(2, stageLayout.value.titleLines.length + stageLayout.value.artistLines.length),
);

const beatMeter = computed(() =>
  computeBeatMeterState(stage.timeRemainingMs.value, stage.durationMs.value),
);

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
        color: { dark: '#0e0d12', light: '#ffffff' },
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
  <div
    class="ms-stage-shell mx-auto w-full flex flex-col"
    :class="isActivePlay ? 'ms-stage-tv-canvas gap-2' : 'gap-4'"
  >
    <!-- Connecting / Error / Revoked State -->
    <section
      v-if="stage.connecting.value && !stage.connected.value"
      class="ms-card p-8 text-center mx-auto my-auto max-w-xl"
    >
      <div class="ms-spinner text-accent mb-3 w-8 h-8" role="status">
        <span class="sr-only">Connecting Stage Display...</span>
      </div>
      <h1 class="cp-poster text-3xl mb-2">Connecting Stage Display...</h1>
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
      <h1 class="cp-poster text-4xl mb-2">
        {{ stage.revoked.value ? 'Stage Display Link Revoked' : 'Stage Display Unavailable' }}
      </h1>
      <p class="text-ink-muted mb-0">{{ stage.errorMessage.value }}</p>
    </section>

    <!-- Live Read-Only Stage Display -->
    <template v-else-if="stage.roomCode.value">
      <header class="ms-stage-header px-4 py-2.5">
        <div class="flex items-center gap-3 flex-wrap">
          <div class="flex items-center gap-2">
            <Music :size="20" class="text-accent" aria-hidden="true" />
            <span class="cp-poster text-2xl tracking-wide text-white leading-none">Musically</span>
          </div>
          <div class="hidden sm:block w-px h-6 bg-white/20" aria-hidden="true"></div>
          <div class="flex items-baseline gap-2">
            <span class="text-xs uppercase font-bold tracking-wider ms-stage-label-muted">Room</span>
            <span class="ms-stage-header-code cp-mono">{{ stage.roomCode.value }}</span>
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
            :class="
              stage.eventTitle.value
                ? 'text-xs text-accent font-semibold'
                : 'text-2xl font-bold text-ink leading-tight'
            "
            data-testid="stage-league-name"
          >
            {{ stage.leagueName.value }}
          </div>
        </div>
        <div v-else class="hidden lg:block"></div>

        <div class="flex items-center gap-3 flex-wrap lg:justify-end">
          <span
            v-if="stage.status.value !== RoomStatus.Lobby"
            class="text-base sm:text-lg font-bold text-white"
          >
            Round {{ stage.gameRoundNumber.value || 1 }} / {{ stage.totalRounds.value }} &middot;
            Song {{ stage.songNumber.value || 1 }} / {{ stage.effectiveSongsInRound.value }}
          </span>
          <span class="text-sm sm:text-base ms-stage-label-muted">
            {{ stage.activePlayerCount.value }} players
          </span>
          <span v-if="stage.reconnecting.value" class="text-accent text-xs font-semibold">
            Reconnecting...
          </span>
        </div>
      </header>

      <div
        v-if="
          stage.roundTheme.value?.isThemeRound &&
          (stage.roundTheme.value.revealedThemeAnswer || stage.roundTheme.value.hasAnyWinner)
        "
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
          {{
            stage.roundTheme.value.revealedThemeAnswer
              ? `Round Theme: ${stage.roundTheme.value.revealedThemeAnswer}`
              : 'Theme Solved!'
          }}
        </span>
      </div>

      <!-- LOBBY: Room Code + QR + Auto-Scrolling Paginated Roster -->
      <div
        v-if="stage.status.value === RoomStatus.Lobby"
        class="grid grid-cols-1 lg:grid-cols-12 gap-4 flex-1"
      >
        <div class="lg:col-span-5">
          <section
            class="ms-card p-6 md:p-8 text-center h-full flex flex-col justify-center items-center gap-3"
          >
            <div class="text-xs uppercase text-ink-muted font-bold tracking-wider">
              {{ stage.eventTitle.value || 'Join the Game' }}
            </div>
            <div class="ms-stage-room-code cp-mono">{{ stage.roomCode.value }}</div>
            <div v-if="qrCodeDataUrl" class="ms-qr-frame">
              <img
                :src="qrCodeDataUrl"
                :alt="`QR code to join room ${stage.roomCode.value}`"
                width="260"
                height="260"
              />
            </div>
            <div class="text-base text-info break-all font-semibold">{{ stage.joinUrl.value }}</div>
            <p class="text-ink-muted text-xs mb-0">
              Scan the QR code or visit
              <code class="text-accent font-mono">/play/{{ stage.roomCode.value }}</code> on your
              phone.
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

      <!-- ACTIVE PLAY: Locked-Geometry Proportional Board + Bottom-Center Straddle Pill Timer -->
      <template v-else-if="isActivePlay">
        <div
          class="flex-1 flex flex-col justify-center items-center gap-[clamp(0.75rem,3.2cqh,2.25rem)] min-h-0 px-2"
        >
          <div
            v-if="stage.status.value === RoomStatus.Buffering"
            class="text-center text-ink-muted"
          >
            <div class="ms-spinner text-accent mb-3 w-8 h-8" role="status"></div>
            <div class="cp-poster text-3xl text-white">Get Ready &mdash; Loading Next Track</div>
          </div>

          <template v-else>
            <div
              v-if="stage.status.value === RoomStatus.Paused"
              class="ms-alert ms-alert-warning text-center text-base sm:text-lg flex items-center justify-center gap-2"
            >
              <PauseCircle :size="20" aria-hidden="true" />
              <span>Paused &mdash; waiting for host audio to resume</span>
            </div>

            <div
              v-if="stage.currentTitleMask.value.trim().length > 0"
              class="flex flex-col items-center w-full"
            >
              <div class="cp-poster text-white ms-stage-board-label">Title</div>
              <RevealBoard
                :mask="stage.currentTitleMask.value"
                variant="title"
                label="Stage song title reveal board"
                :is-paused="stage.status.value === RoomStatus.Paused"
                stage-mode
                :stage-lines="stageLayout.titleLines"
                :stage-cols="stageLayout.cols"
                :stage-total-rows="stageTotalRows"
              />
            </div>

            <div
              v-if="stage.currentArtistMask.value.trim().length > 0"
              class="flex flex-col items-center w-full"
            >
              <div class="cp-poster text-white ms-stage-board-label">Artist</div>
              <RevealBoard
                :mask="stage.currentArtistMask.value"
                variant="artist"
                label="Stage artist reveal board"
                :is-paused="stage.status.value === RoomStatus.Paused"
                stage-mode
                :stage-lines="stageLayout.artistLines"
                :stage-cols="stageLayout.cols"
                :stage-total-rows="stageTotalRows"
              />
            </div>
          </template>
        </div>

        <!-- Option C: Bottom-Center Straddle Pill Timer (30 Left-to-Right Beat Meter Blocks) -->
        <div
          class="ms-stage-beat-wrap"
          data-testid="stage-beat-meter"
          role="timer"
          :aria-label="`Time remaining ${formatDurationMs(stage.timeRemainingMs.value)}`"
        >
          <div class="ms-stage-beat-track" aria-hidden="true">
            <span
              v-for="idx in beatMeterIndices"
              :key="idx"
              class="ms-stage-beat-block"
              :class="{
                'ms-stage-beat-block--lit': idx < beatMeter.litBlocks && !beatMeter.isUrgent,
                'ms-stage-beat-block--urgent': idx < beatMeter.litBlocks && beatMeter.isUrgent,
              }"
            ></span>
          </div>
          <div
            class="ms-stage-timer-pill cp-mono"
            :class="{ 'ms-stage-timer-pill--urgent': beatMeter.isUrgent }"
          >
            {{ formatDurationMs(stage.timeRemainingMs.value) }}
          </div>
        </div>
      </template>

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
                class="text-xs uppercase font-bold tracking-wider"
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
            <h3 class="cp-poster text-3xl text-ink mb-2">Standings Hidden</h3>
            <p class="mb-0">Scores will be revealed at the end of this round.</p>
          </section>
          <section v-else class="ms-card p-4 h-full">
            <ChunkedLeaderboardReveal
              :key="`summary-${stage.gameRoundNumber.value}-${stage.songNumber.value}-${stage.status.value}`"
              :players="stage.secondaryBoardPlayers.value"
              :title="stage.secondaryBoardTitle.value"
              :revealed-step-index="stage.revealedStepIndex.value"
              :immediate="
                stage.scoreboardRevealed.value || stage.scoreboardRevealIntervalMs.value === 0
              "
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
          <div class="text-xs uppercase text-accent font-bold tracking-wider mb-1">
            Game Ended
          </div>
          <h1 class="cp-poster text-4xl sm:text-5xl mb-0">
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
            :immediate="
              stage.scoreboardRevealed.value || stage.scoreboardRevealIntervalMs.value === 0
            "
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
  max-width: 96rem;
  min-height: calc(100dvh - 1.5rem);
}

.ms-stage-tv-canvas {
  container-type: size;
  height: calc(100dvh - 1.5rem);
  overflow-x: hidden;
  overflow-y: auto;
  display: flex;
  flex-direction: column;
  justify-content: space-between;
  gap: clamp(0.5rem, 2cqh, 1.25rem);
}

.ms-stage-header {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: 0.75rem 1rem;
  background-color: var(--color-elevated);
  border: 1px solid rgba(255, 255, 255, 0.14);
  border-radius: max(10px, 1.1cqi);
}

@media (min-width: 992px) {
  .ms-stage-header {
    display: grid;
    grid-template-columns: 1fr auto 1fr;
    align-items: center;
  }
}

.ms-stage-label-muted {
  color: #9e94a0;
}

.ms-stage-header-code {
  color: var(--color-accent);
  font-size: clamp(1.35rem, 2.3cqi, 2rem);
  font-weight: 800;
  letter-spacing: 0.22em;
  line-height: 1;
}

.ms-stage-room-code {
  color: var(--color-accent);
  font-size: clamp(2.5rem, 1.5rem + 4vw, 4.5rem);
  font-weight: 800;
  letter-spacing: 0.25rem;
  line-height: 1;
}

.ms-stage-board-label {
  font-size: max(1.1rem, 2.5cqi);
  margin-bottom: max(0.5rem, 1.25cqi);
  letter-spacing: 0.08em;
}

/* Option C: Bottom-Center Straddle Pill Timer */
.ms-stage-beat-wrap {
  position: relative;
  flex-shrink: 0;
  width: 100%;
  min-height: max(3.25rem, 7.5cqh);
  display: flex;
  align-items: center;
  justify-content: center;
  padding: max(0.65rem, 1.4cqh) max(0.5rem, 1.5cqi);
}

.ms-stage-beat-track {
  display: grid;
  grid-template-columns: repeat(30, minmax(0, 1fr));
  gap: max(2px, 0.45cqi);
  width: 100%;
  height: max(8px, 1.3cqi);
}

.ms-stage-beat-block {
  border-radius: max(2px, 0.25cqi);
  background-color: rgba(255, 255, 255, 0.12);
}

.ms-stage-beat-block--lit {
  background-color: var(--color-gold);
}

.ms-stage-beat-block--urgent {
  background-color: var(--color-accent);
}

.ms-stage-timer-pill {
  position: absolute;
  z-index: 10;
  background-color: var(--color-canvas);
  border: max(1.5px, 0.2cqi) solid var(--color-gold);
  color: #ffffff;
  font-size: clamp(1.1rem, min(2.6cqi, 4.2cqh), 2.4rem);
  font-weight: 800;
  line-height: 1;
  padding: max(0.28rem, 0.45cqi) max(0.75rem, 1.4cqi);
  border-radius: max(6px, 0.8cqi);
}

.ms-stage-timer-pill--urgent {
  border-color: var(--color-accent);
  color: var(--color-accent);
}
</style>
