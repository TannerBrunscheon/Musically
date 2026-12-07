<script setup lang="ts">
import { onMounted, onUnmounted, watch } from 'vue';
import { useRoute, useRouter } from 'vue-router';
import PlayerJoinForm from '@/components/player/PlayerJoinForm.vue';
import PlayerPlayingPanel from '@/components/player/PlayerPlayingPanel.vue';
import PlayerSummaryPanel from '@/components/player/PlayerSummaryPanel.vue';
import { usePlayerRoom } from '@/composables/usePlayerRoom';
import { useAuthStore } from '@/stores/useAuthStore';
import { RoomStatus } from '@/types/game';
import { normalizeRoomCode } from '@/utils/sessionStorage';

const route = useRoute();
const router = useRouter();
const authStore = useAuthStore();
const player = usePlayerRoom(route, router, authStore);

watch(
  () => route.params.roomCode,
  (param) => {
    if (typeof param === 'string' && param.trim()) {
      player.roomCodeInput.value = normalizeRoomCode(param);
    }
  },
  { immediate: true },
);

watch(
  () => authStore.displayName,
  (name) => {
    if (
      name &&
      (!player.displayNameInput.value.trim() ||
        (!player.nameEditedByUser.value && !player.joinedRoomCode.value))
    ) {
      player.displayNameInput.value = name;
    }
  },
  { immediate: true },
);

watch(
  () => [authStore.initialized, authStore.isAuthenticated] as const,
  ([initialized, authenticated]) => {
    player.handleAuthStateChange(initialized, authenticated);
  },
  { immediate: true },
);

onMounted(() => {
  player.mount();
});

onUnmounted(() => {
  player.cleanup();
});

defineExpose({
  joinedRoomCode: player.joinedRoomCode,
  joinedDisplayName: player.joinedDisplayName,
  status: player.status,
  gameRoundNumber: player.gameRoundNumber,
  songNumber: player.songNumber,
  effectiveSongsInRound: player.effectiveSongsInRound,
  fullScoreboards: player.fullScoreboards,
  primaryPlacementRank: player.primaryPlacementRank,
  secondaryPlacementRank: player.secondaryPlacementRank,
});
</script>

<template>
  <div class="mx-auto w-100" style="max-width: 46rem">
    <PlayerJoinForm
      v-if="!player.joinedRoomCode.value"
      v-model:room-code-input="player.roomCodeInput.value"
      v-model:display-name-input="player.displayNameInput.value"
      :is-authenticated="authStore.isAuthenticated"
      :joining="player.joining.value"
      :shuffling-name="player.shufflingName.value"
      :join-error="player.joinError.value"
      @submit-join="player.handleJoinSubmit"
      @shuffle-name="player.handleShuffleGuestName"
      @sign-in-save="authStore.login(route.fullPath || '/play')"
      @name-edited="player.nameEditedByUser.value = true"
    />

    <div v-else class="d-flex flex-column gap-3">
      <!-- Status Header -->
      <section class="ms-card p-3">
        <div class="d-flex justify-content-between align-items-center flex-wrap gap-2">
          <div class="d-flex align-items-center gap-2 flex-wrap">
            <span class="badge text-bg-warning text-dark ms-room-code px-2 py-1">
              {{ player.joinedRoomCode.value }}
            </span>
            <span class="fw-semibold">{{ player.joinedDisplayName.value }}</span>
            <span
              v-if="player.gameRoundNumber.value > 0 || player.roundNumber.value > 0"
              class="badge text-bg-dark border border-secondary"
            >
              Round {{ player.gameRoundNumber.value || player.roundNumber.value }}/{{
                player.totalRounds.value
              }}
              <span class="text-info ms-1">
                &middot; Song {{ player.songNumber.value || 1 }}/{{
                  player.effectiveSongsInRound.value
                }}
              </span>
            </span>
            <span
              v-if="player.roundPlaylistName.value"
              class="badge text-bg-dark border border-secondary-subtle text-secondary"
            >
              {{ player.roundPlaylistName.value }}
            </span>
          </div>

          <div class="d-flex align-items-center gap-2">
            <span v-if="player.reconnecting.value" class="badge text-bg-warning text-dark">
              <i class="bi bi-wifi-off me-1"></i>Reconnecting...
            </span>
            <span class="badge text-bg-primary fs-6">
              {{ player.callerTotalScore.value.toLocaleString() }} pts
            </span>
            <button
              type="button"
              class="btn btn-sm btn-outline-secondary"
              title="Leave room"
              @click="player.handleLeaveRoom"
            >
              <i class="bi bi-door-open"></i>
            </button>
          </div>
        </div>
      </section>

      <section v-if="player.status.value === RoomStatus.Lobby" class="ms-card p-4 text-center">
        <div class="mb-3">
          <i class="bi bi-headphones display-4 text-warning"></i>
        </div>
        <h2 class="h4 fw-bold mb-2">You're In!</h2>
        <p class="text-secondary mb-0">
          Keep your eyes on this screen and your ears on the host's speakers. The host will start
          Round 1 shortly.
        </p>
      </section>

      <section
        v-else-if="player.status.value === RoomStatus.Buffering"
        class="ms-card p-4 text-center"
      >
        <div class="spinner-border text-warning mb-3" role="status"></div>
        <h2 class="h5 fw-bold mb-1">Get Ready for Round {{ player.roundNumber.value + 1 }}</h2>
        <p class="text-secondary small mb-0">Host is cueing up the next track...</p>
      </section>

      <PlayerPlayingPanel
        v-else-if="
          player.status.value === RoomStatus.Playing ||
          player.status.value === RoomStatus.Paused
        "
        v-model:guess-input="player.guessInput.value"
        :status="player.status.value"
        :time-remaining-ms="player.timeRemainingMs.value"
        :progress-percent="player.progressPercent.value"
        :current-title-mask="player.currentTitleMask.value"
        :current-artist-mask="player.currentArtistMask.value"
        :has-solved-title="player.hasSolvedTitle.value"
        :has-solved-artist="player.hasSolvedArtist.value"
        :has-solved-current-round="player.hasSolvedCurrentRound.value"
        :personal-outcome="player.personalOutcome.value"
        :rejected-feedback="player.rejectedFeedback.value"
        :cooldown-remaining-ms="player.cooldownRemainingMs.value"
        :cooldown-percent="player.cooldownPercent.value"
        :submitting-guess="player.submittingGuess.value"
        :can-submit-guess="player.canSubmitGuess.value"
        @submit-guess="player.handleSubmitGuess"
      />

      <PlayerSummaryPanel
        v-else
        :status="player.status.value"
        :game-round-number="player.gameRoundNumber.value"
        :round-number="player.roundNumber.value"
        :total-rounds="player.totalRounds.value"
        :song-number="player.songNumber.value"
        :round-summary="player.roundSummary.value"
        :personal-outcome="player.personalOutcome.value"
        :has-solved-current-round="player.hasSolvedCurrentRound.value"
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
        :is-authenticated="authStore.isAuthenticated"
        :auth-display-name="authStore.displayName"
        :claiming-stats="player.claimingStats.value"
        :claim-result-message="player.claimResultMessage.value"
        :claim-error-message="player.claimErrorMessage.value"
        @sign-up-and-claim="player.handleSignUpAndClaim"
        @inline-claim="player.handleInlineClaim(false)"
        @leave-room="player.handleLeaveRoom"
      />
    </div>
  </div>
</template>
