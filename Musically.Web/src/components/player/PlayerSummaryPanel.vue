<script setup lang="ts">
import { useRoute } from 'vue-router';
import LeaderboardPanel from '@/components/LeaderboardPanel.vue';
import { useGuestClaim } from '@/composables/useGuestClaim';
import { useReplayNavigation } from '@/composables/replay/useReplayNavigation';
import { useAuthStore } from '@/stores/useAuthStore';
import {
  type PlayerSolveOutcome,
  type PlayerSummaryDto,
  RoomStatus,
  type RoundSummaryInfo,
} from '@/types/game';

const props = defineProps<{
  roomCode?: string;
  playerSessionId: string;
  status: RoomStatus;
  gameRoundNumber: number;
  roundNumber: number;
  totalRounds: number;
  songNumber: number;
  roundSummary: RoundSummaryInfo | null;
  personalOutcome: PlayerSolveOutcome | null;
  hasSolvedCurrentSong: boolean;
  callerTotalScore: number;
  callerRoundScore: number;
  roundsSolvedCount: number;
  primaryPlacementRank: number | null;
  secondaryPlacementRank: number | null;
  finalRank: number | null;
  primaryBoardTitle: string;
  secondaryBoardTitle: string;
  primaryBoardPlayers: PlayerSummaryDto[];
  secondaryBoardPlayers: PlayerSummaryDto[];
  joinedDisplayName: string;
  hideLiveScoresUntilSummary?: boolean;
}>();

const emit = defineEmits<{
  (e: 'leave-room'): void;
  (e: 'adopted-display-name', displayName: string): void;
}>();

const route = useRoute();
const authStore = useAuthStore();
const guestClaim = useGuestClaim(authStore, props.playerSessionId, (name) =>
  emit('adopted-display-name', name),
);
const { replayHref, openReplay } = useReplayNavigation(
  () => props.roomCode || (typeof route?.params?.roomCode === 'string' ? route.params.roomCode : ''),
);
</script>

<template>
  <!-- SONG SUMMARY / ROUND SUMMARY (Immediate dual leaderboards + placement) -->
  <section
    v-if="status === RoomStatus.SongSummary || status === RoomStatus.RoundSummary"
    class="ms-card p-3 p-md-4 d-flex flex-column gap-3 gap-md-4"
    :class="status === RoomStatus.RoundSummary ? 'border-warning' : ''"
    :data-testid="
      status === RoomStatus.RoundSummary
        ? 'player-round-summary-banner'
        : 'player-song-summary-banner'
    "
  >
    <div>
      <span
        class="small text-uppercase fw-semibold"
        :class="status === RoomStatus.RoundSummary ? 'text-warning' : 'text-info'"
      >
        {{
          status === RoomStatus.SongSummary
            ? `Round ${gameRoundNumber || 1} · Song ${songNumber || 1} Answer`
            : `Round ${gameRoundNumber || roundNumber} Complete`
        }}
      </span>
    </div>
    <div class="d-flex align-items-center gap-3">
      <img
        v-if="roundSummary?.albumArtUrl"
        :src="roundSummary.albumArtUrl"
        :alt="roundSummary.title"
        class="ms-album-art"
      />
      <div v-else class="ms-album-placeholder">
        <i class="bi bi-music-note-beamed fs-2 text-warning"></i>
      </div>
      <div class="min-w-0">
        <h2 class="h4 fw-bold mb-1 text-truncate">{{ roundSummary?.title || 'Round Complete' }}</h2>
        <div class="text-secondary text-truncate">{{ roundSummary?.artist || '' }}</div>
      </div>
    </div>

    <div class="ms-subcard p-3">
      <div class="row text-center g-2">
        <div class="col-4">
          <div class="small text-secondary">
            {{ status === RoomStatus.SongSummary ? 'Song Rank' : 'Round Rank' }}
          </div>
          <div class="fs-5 fw-bold text-info">
            {{ primaryPlacementRank ? `#${primaryPlacementRank}` : '—' }}
          </div>
        </div>
        <div class="col-4">
          <div class="small text-secondary">
            {{ status === RoomStatus.SongSummary ? 'Round Rank' : 'Game Rank' }}
          </div>
          <div class="fs-5 fw-bold text-warning">
            {{ secondaryPlacementRank ? `#${secondaryPlacementRank}` : '—' }}
          </div>
        </div>
        <div class="col-4">
          <div class="small text-secondary">Total Score</div>
          <div class="fs-5 fw-bold">{{ callerTotalScore.toLocaleString() }}</div>
        </div>
      </div>
      <div class="text-center mt-2 pt-2 border-top border-secondary-subtle small">
        <template v-if="personalOutcome">
          <span
            class="badge me-2"
            :class="personalOutcome.fullySolved ? 'text-bg-success' : 'text-bg-info'"
          >
            +{{ personalOutcome.pointsAwarded }} song pts
          </span>
          <span class="text-secondary">Round: {{ callerRoundScore.toLocaleString() }} pts</span>
        </template>
        <template v-else-if="hasSolvedCurrentSong">
          <span class="text-success fw-semibold">You nailed that track!</span>
        </template>
        <template v-else>
          <span class="text-secondary">
            Next {{ status === RoomStatus.SongSummary ? 'song' : 'round' }} starting soon...
          </span>
        </template>
      </div>
    </div>

    <div
      v-if="status === RoomStatus.SongSummary && hideLiveScoresUntilSummary"
      class="ms-subcard p-3 text-center text-secondary small"
      data-testid="player-hidden-standings-notice"
    >
      <i class="bi bi-eye-slash me-1"></i>Standings will be revealed at the end of the round.
    </div>
    <template v-else>
      <LeaderboardPanel
        :players="primaryBoardPlayers"
        :title="primaryBoardTitle"
        :max-entries="Math.max(15, primaryBoardPlayers.length)"
        show-last-song-points
        :highlight-display-name="joinedDisplayName"
      />

      <LeaderboardPanel
        :players="secondaryBoardPlayers"
        :title="secondaryBoardTitle"
        :max-entries="Math.max(15, secondaryBoardPlayers.length)"
        show-last-song-points
        :highlight-display-name="joinedDisplayName"
      />
    </template>
  </section>

  <!-- FINISHED -->
  <section v-else-if="status === RoomStatus.Finished" class="ms-card p-3 p-md-4 d-flex flex-column gap-3 gap-md-4">
    <div class="text-center">
      <span class="badge text-bg-warning text-dark mb-2">Final Results</span>
      <h2 class="h3 fw-bold mb-1">Game Over!</h2>
      <p class="text-secondary small mb-0">{{ totalRounds }} rounds played</p>
    </div>

    <div class="ms-subcard p-3">
      <div class="row text-center g-2">
        <div class="col-4">
          <div class="small text-secondary">Final Rank</div>
          <div class="fs-4 fw-bold text-warning">{{ finalRank ? `#${finalRank}` : '—' }}</div>
        </div>
        <div class="col-4">
          <div class="small text-secondary">Game Score</div>
          <div class="fs-4 fw-bold">{{ callerTotalScore.toLocaleString() }}</div>
        </div>
        <div class="col-4">
          <div class="small text-secondary">Songs Solved</div>
          <div class="fs-4 fw-bold">{{ roundsSolvedCount }}</div>
        </div>
      </div>
    </div>

    <div class="ms-subcard p-3 d-flex flex-column flex-sm-row justify-content-between align-items-stretch align-items-sm-center gap-2">
      <template v-if="!authStore.isAuthenticated">
        <div class="small text-secondary">Save this game to your permanent Musically profile!</div>
        <button
          type="button"
          class="btn btn-warning fw-bold text-dark ms-touch-target"
          @click="guestClaim.startSignUpAndClaim(route.fullPath || '/play')"
        >
          <i class="bi bi-trophy me-2"></i>Sign In &amp; Claim These Stats
        </button>
      </template>
      <template v-else>
        <div class="small text-secondary">
          Signed in as <strong class="text-light">{{ authStore.displayName }}</strong>. Link any guest
          history from this browser:
        </div>
        <button
          type="button"
          class="btn btn-outline-warning fw-semibold ms-touch-target"
          :disabled="guestClaim.claimingStats.value"
          @click="guestClaim.claimGuestStats(false)"
        >
          <span
            v-if="guestClaim.claimingStats.value"
            class="spinner-border spinner-border-sm me-2"
          ></span>
          <i v-else class="bi bi-cloud-arrow-up me-1"></i>Claim These Stats
        </button>
      </template>
    </div>

    <div v-if="guestClaim.claimResultMessage.value" class="alert alert-success py-2 small mb-0">
      {{ guestClaim.claimResultMessage.value }}
    </div>
    <div v-if="guestClaim.claimErrorMessage.value" class="alert alert-warning py-2 small mb-0">
      {{ guestClaim.claimErrorMessage.value }}
    </div>

    <LeaderboardPanel
      :players="secondaryBoardPlayers"
      :title="secondaryBoardTitle"
      :max-entries="Math.max(15, secondaryBoardPlayers.length)"
      show-podium
      :highlight-display-name="joinedDisplayName"
    />

    <div class="d-flex flex-column flex-sm-row gap-2">
      <a
        v-if="replayHref"
        :href="replayHref"
        class="btn btn-outline-info fw-semibold ms-touch-target"
        @click.prevent="openReplay"
      >
        <i class="bi bi-film me-2"></i>Watch Replay
      </a>
      <button
        type="button"
        class="btn btn-outline-light flex-grow-1 ms-touch-target"
        @click="emit('leave-room')"
      >
        <i class="bi bi-arrow-left me-2"></i>Join Another Room
      </button>
    </div>
  </section>
</template>
