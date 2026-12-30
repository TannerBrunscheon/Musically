<script setup lang="ts">
import { ArrowLeft, CloudUpload, EyeOff, Film, Music, Trophy } from '@lucide/vue';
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
    class="ms-card p-3.5 md:p-5 flex flex-col gap-3 md:gap-4"
    :class="status === RoomStatus.RoundSummary ? 'border-accent' : ''"
    :data-testid="
      status === RoomStatus.RoundSummary
        ? 'player-round-summary-banner'
        : 'player-song-summary-banner'
    "
  >
    <div>
      <span
        class="text-xs uppercase font-semibold"
        :class="status === RoomStatus.RoundSummary ? 'text-accent' : 'text-info'"
      >
        {{
          status === RoomStatus.SongSummary
            ? `Round ${gameRoundNumber || 1} · Song ${songNumber || 1} Answer`
            : `Round ${gameRoundNumber || roundNumber} Complete`
        }}
      </span>
    </div>
    <div class="flex items-center gap-3">
      <img
        v-if="roundSummary?.albumArtUrl"
        :src="roundSummary.albumArtUrl"
        :alt="roundSummary.title"
        class="ms-album-art"
      />
      <div v-else class="ms-album-placeholder">
        <Music :size="32" class="text-accent" aria-hidden="true" />
      </div>
      <div class="min-w-0">
        <h2 class="text-xl font-bold mb-1">{{ roundSummary?.title || 'Round Complete' }}</h2>
        <div class="text-ink-muted">{{ roundSummary?.artist || '' }}</div>
      </div>
    </div>

    <div class="ms-subcard p-3">
      <div class="grid grid-cols-3 text-center gap-2">
        <div>
          <div class="text-xs text-ink-muted">
            {{ status === RoomStatus.SongSummary ? 'Song Rank' : 'Round Rank' }}
          </div>
          <div class="text-lg font-bold text-info">
            {{ primaryPlacementRank ? `#${primaryPlacementRank}` : '—' }}
          </div>
        </div>
        <div>
          <div class="text-xs text-ink-muted">
            {{ status === RoomStatus.SongSummary ? 'Round Rank' : 'Game Rank' }}
          </div>
          <div class="text-lg font-bold text-accent">
            {{ secondaryPlacementRank ? `#${secondaryPlacementRank}` : '—' }}
          </div>
        </div>
        <div>
          <div class="text-xs text-ink-muted">Total Score</div>
          <div class="text-lg font-bold">{{ callerTotalScore.toLocaleString() }}</div>
        </div>
      </div>
      <div class="text-center mt-2 pt-2 border-t border-white/10 text-xs">
        <template v-if="personalOutcome">
          <span
            class="ms-badge mr-2"
            :class="personalOutcome.fullySolved ? 'ms-badge-success' : 'ms-badge-info'"
          >
            +{{ personalOutcome.pointsAwarded }} song pts
          </span>
          <span class="text-ink-muted">Round: {{ callerRoundScore.toLocaleString() }} pts</span>
        </template>
        <template v-else-if="hasSolvedCurrentSong">
          <span class="text-success font-semibold">You nailed that track!</span>
        </template>
        <template v-else>
          <span class="text-ink-muted">
            Next {{ status === RoomStatus.SongSummary ? 'song' : 'round' }} starting soon...
          </span>
        </template>
      </div>
    </div>

    <div
      v-if="status === RoomStatus.SongSummary && hideLiveScoresUntilSummary"
      class="ms-subcard p-3 text-center text-ink-muted text-xs inline-flex items-center justify-center gap-1.5"
      data-testid="player-hidden-standings-notice"
    >
      <EyeOff :size="14" aria-hidden="true" />
      <span>Standings will be revealed at the end of the round.</span>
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
  <section v-else-if="status === RoomStatus.Finished" class="ms-card p-3.5 md:p-5 flex flex-col gap-3 md:gap-4">
    <div class="text-center">
      <span class="ms-badge ms-badge-accent mb-2">Final Results</span>
      <h2 class="text-2xl font-bold mb-1">Game Over!</h2>
      <p class="text-ink-muted text-xs mb-0">{{ totalRounds }} rounds played</p>
    </div>

    <div class="ms-subcard p-3">
      <div class="grid grid-cols-3 text-center gap-2">
        <div>
          <div class="text-xs text-ink-muted">Final Rank</div>
          <div class="text-2xl font-bold text-accent">{{ finalRank ? `#${finalRank}` : '—' }}</div>
        </div>
        <div>
          <div class="text-xs text-ink-muted">Game Score</div>
          <div class="text-2xl font-bold">{{ callerTotalScore.toLocaleString() }}</div>
        </div>
        <div>
          <div class="text-xs text-ink-muted">Songs Solved</div>
          <div class="text-2xl font-bold">{{ roundsSolvedCount }}</div>
        </div>
      </div>
    </div>

    <div class="ms-subcard p-3 flex flex-col sm:flex-row justify-between items-stretch sm:items-center gap-2">
      <template v-if="!authStore.isAuthenticated">
        <div class="text-xs text-ink-muted">Save this game to your permanent Musically profile!</div>
        <button
          type="button"
          class="ms-btn ms-btn-accent ms-touch-target shrink-0"
          @click="guestClaim.startSignUpAndClaim(route.fullPath || '/play')"
        >
          <Trophy :size="16" aria-hidden="true" />
          <span>Sign In &amp; Claim These Stats</span>
        </button>
      </template>
      <template v-else>
        <div class="text-xs text-ink-muted">
          Signed in as <strong class="text-ink">{{ authStore.displayName }}</strong>. Link any guest
          history from this browser:
        </div>
        <button
          type="button"
          class="ms-btn ms-btn-outline-accent ms-touch-target shrink-0"
          :disabled="guestClaim.claimingStats.value"
          @click="guestClaim.claimGuestStats(false)"
        >
          <span v-if="guestClaim.claimingStats.value" class="ms-spinner w-4 h-4"></span>
          <CloudUpload v-else :size="16" aria-hidden="true" />
          <span>Claim These Stats</span>
        </button>
      </template>
    </div>

    <div v-if="guestClaim.claimResultMessage.value" class="ms-alert ms-alert-success py-2 text-xs mb-0">
      {{ guestClaim.claimResultMessage.value }}
    </div>
    <div v-if="guestClaim.claimErrorMessage.value" class="ms-alert ms-alert-warning py-2 text-xs mb-0">
      {{ guestClaim.claimErrorMessage.value }}
    </div>

    <LeaderboardPanel
      :players="secondaryBoardPlayers"
      :title="secondaryBoardTitle"
      :max-entries="Math.max(15, secondaryBoardPlayers.length)"
      show-podium
      :highlight-display-name="joinedDisplayName"
    />

    <div class="flex flex-col sm:flex-row gap-2">
      <a
        v-if="replayHref"
        :href="replayHref"
        class="ms-btn ms-btn-outline-light border-info/60 text-info ms-touch-target"
        @click.prevent="openReplay"
      >
        <Film :size="16" aria-hidden="true" />
        <span>Watch Replay</span>
      </a>
      <button
        type="button"
        class="ms-btn ms-btn-outline-light flex-1 ms-touch-target"
        @click="emit('leave-room')"
      >
        <ArrowLeft :size="16" aria-hidden="true" />
        <span>Join Another Room</span>
      </button>
    </div>
  </section>
</template>
