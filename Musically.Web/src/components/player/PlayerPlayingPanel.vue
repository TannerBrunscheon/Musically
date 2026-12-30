<script setup lang="ts">
import { computed, toRef } from 'vue';
import RevealBoard from '@/components/RevealBoard.vue';
import { usePlayerGuess } from '@/composables/player/usePlayerGuess';
import { type PlayerSolveOutcome, RoomStatus } from '@/types/game';
import { formatDurationMs } from '@/utils/maskUtils';

const props = defineProps<{
  joinedRoomCode: string | null;
  currentRoundId: string | null;
  playerSessionId: string;
  status: RoomStatus;
  timeRemainingMs: number;
  progressPercent: number;
  currentTitleMask: string;
  currentArtistMask: string;
  hasSolvedTitle: boolean;
  hasSolvedArtist: boolean;
  hasSolvedCurrentSong: boolean;
  hasPassedCurrentSong?: boolean;
  allowPlayerPass?: boolean;
  personalOutcome: PlayerSolveOutcome | null;
}>();

const emit = defineEmits<{
  pass: [];
}>();

const guess = usePlayerGuess({
  joinedRoomCode: toRef(props, 'joinedRoomCode'),
  currentRoundId: toRef(props, 'currentRoundId'),
  playerSessionId: props.playerSessionId,
  status: toRef(props, 'status'),
  hasSolvedCurrentSong: toRef(props, 'hasSolvedCurrentSong'),
});

const guessPlaceholder = computed(() => {
  if (props.hasSolvedTitle && !props.hasSolvedArtist) {
    return 'Song solved! Now guess the artist...';
  }
  if (!props.hasSolvedTitle && props.hasSolvedArtist) {
    return 'Artist solved! Now guess the song title...';
  }
  return 'Guess song title or artist...';
});

const rejectedMessage = computed(() => {
  const reason = guess.rejectedFeedback.value?.reason;
  if (!reason) {
    return '';
  }
  if (reason === 'AlreadySolvedTitle') {
    return 'You already solved the song title — now guess the artist!';
  }
  if (reason === 'AlreadySolvedArtist') {
    return 'You already solved the artist — now guess the song title!';
  }
  if (reason === 'WrongGuess') {
    return 'Not quite — try again after cooldown.';
  }
  if (reason === 'PlayerPassed') {
    return 'You gave up on this song.';
  }
  if (reason === 'MaxGuessesReached') {
    return 'You have reached the max guesses for this song.';
  }
  return reason;
});
</script>

<template>
  <div v-if="status === RoomStatus.Paused" class="alert alert-warning mb-0 fw-semibold" role="status" aria-live="polite">
    <i class="bi bi-pause-circle-fill me-2"></i>
    Round paused — waiting for host audio to resume.
  </div>

  <section class="ms-card p-2 p-sm-3 p-md-4 d-flex flex-column gap-2 gap-md-3">
    <div class="d-flex justify-content-between align-items-center">
      <span class="small text-uppercase text-secondary fw-semibold">
        <span class="d-none d-sm-inline">Guess Song Title &amp; Artist (Any Order)</span>
        <span class="d-sm-none">Title &amp; Artist (Any Order)</span>
      </span>
      <span class="fw-bold font-monospace">
        {{ formatDurationMs(timeRemainingMs) }}
      </span>
    </div>

    <progress
      class="ms-song-progress"
      :class="{ 'ms-song-progress--paused': status === RoomStatus.Paused }"
      :value="progressPercent"
      max="100"
      aria-label="Song progress"
    ></progress>

    <div class="d-flex flex-column gap-2 gap-md-3">
      <div v-if="currentTitleMask.trim().length > 0">
        <div class="d-flex justify-content-between align-items-center mb-1">
          <span class="small text-uppercase text-secondary fw-semibold">
            <i class="bi bi-music-note me-1"></i>Song Title
          </span>
          <span v-if="hasSolvedTitle" class="badge text-bg-success">
            <i class="bi bi-check-lg me-1"></i>Solved
            <template v-if="personalOutcome?.titleSolve">
              +{{ personalOutcome.titleSolve.pointsAwarded }} pts (#{{
                personalOutcome.titleSolve.rankInRound
              }})
            </template>
          </span>
        </div>
        <RevealBoard
          :mask="currentTitleMask"
          label="Song title reveal board"
          :is-paused="status === RoomStatus.Paused"
          :solved="hasSolvedTitle"
        />
      </div>

      <div v-if="currentArtistMask.trim().length > 0">
        <div class="d-flex justify-content-between align-items-center mb-1">
          <span class="small text-uppercase text-secondary fw-semibold">
            <i class="bi bi-person-fill me-1"></i>Artist
          </span>
          <span v-if="hasSolvedArtist" class="badge text-bg-success">
            <i class="bi bi-check-lg me-1"></i>Solved
            <template v-if="personalOutcome?.artistSolve">
              +{{ personalOutcome.artistSolve.pointsAwarded }} pts (#{{
                personalOutcome.artistSolve.rankInRound
              }})
            </template>
          </span>
        </div>
        <RevealBoard
          :mask="currentArtistMask"
          label="Artist reveal board"
          :is-paused="status === RoomStatus.Paused"
          :solved="hasSolvedArtist"
        />
      </div>
    </div>

    <div
      v-if="hasSolvedCurrentSong"
      class="alert alert-success mb-0 py-2 px-3 d-flex justify-content-between align-items-center flex-wrap gap-2"
      role="status"
      aria-live="polite"
    >
      <div>
        <div class="fw-bold fs-6 fs-md-5">
          <i class="bi bi-check-circle-fill me-2"></i>Nailed both Title &amp; Artist!
        </div>
        <div v-if="personalOutcome" class="small">
          Song points: <strong>+{{ personalOutcome.pointsAwarded }} pts</strong>
        </div>
      </div>
      <div v-if="personalOutcome" class="text-end">
        <div class="fs-5 fs-md-4 fw-bold">+{{ personalOutcome.pointsAwarded }} pts</div>
        <div class="small">Total: {{ personalOutcome.totalScore.toLocaleString() }} pts</div>
      </div>
    </div>

    <div
      v-else-if="hasPassedCurrentSong"
      class="alert alert-secondary mb-0 py-2 px-3 d-flex justify-content-between align-items-center flex-wrap gap-2"
      data-testid="player-passed-banner"
    >
      <div>
        <div class="fw-bold">
          <i class="bi bi-skip-forward-circle me-2"></i>You gave up on this song
        </div>
        <div class="small text-secondary">
          <template v-if="personalOutcome">
            Keeping earned partial points: <strong>+{{ personalOutcome.pointsAwarded }} pts</strong>
          </template>
          <template v-else>Waiting for other players to finish...</template>
        </div>
      </div>
    </div>

    <form v-else class="ms-guess-dock d-flex flex-column gap-2" @submit.prevent="guess.submitGuess">
      <div class="input-group input-group-lg">
        <input
          v-model="guess.guessInput.value"
          type="text"
          autocomplete="off"
          autocapitalize="none"
          autocorrect="off"
          spellcheck="false"
          enterkeyhint="send"
          :placeholder="guessPlaceholder"
          class="form-control bg-dark text-light border-secondary"
          :disabled="status !== RoomStatus.Playing"
          data-testid="player-guess-input"
        />
        <button
          type="submit"
          class="btn btn-warning fw-bold text-dark px-3 px-md-4 ms-touch-target"
          :disabled="!guess.canSubmitGuess.value"
          data-testid="player-guess-submit"
        >
          <span v-if="guess.submittingGuess.value" class="spinner-border spinner-border-sm"></span>
          <span v-else>Guess</span>
        </button>
      </div>

      <div v-if="guess.cooldownRemainingMs.value > 0" class="d-flex flex-column gap-1">
        <div
          class="ms-cooldown-track"
          role="progressbar"
          aria-label="Guess cooldown"
          :aria-valuenow="guess.cooldownPercent.value"
          aria-valuemin="0"
          aria-valuemax="100"
        >
          <div
            class="ms-cooldown-fill"
            :style="{
              transform: `scaleX(${Math.max(0, Math.min(1, guess.cooldownPercent.value / 100))})`,
            }"
          ></div>
        </div>
        <div class="small text-warning">
          Cooldown: {{ (guess.cooldownRemainingMs.value / 1000).toFixed(1) }}s
        </div>
      </div>

      <div v-if="guess.rejectedFeedback.value" class="text-danger small fw-semibold" role="alert" aria-live="assertive">
        <i class="bi bi-x-circle me-1"></i>{{ rejectedMessage }}
      </div>

      <div v-if="allowPlayerPass" class="d-flex justify-content-end">
        <button
          type="button"
          class="btn btn-sm btn-outline-secondary ms-touch-target px-3"
          :disabled="status !== RoomStatus.Playing"
          data-testid="player-pass-button"
          @click="emit('pass')"
        >
          <i class="bi bi-skip-forward me-1"></i>Give Up
        </button>
      </div>
    </form>
  </section>
</template>
