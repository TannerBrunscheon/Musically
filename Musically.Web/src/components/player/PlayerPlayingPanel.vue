<script setup lang="ts">
import { Check, CheckCircle2, PauseCircle, SkipForward, XCircle } from '@lucide/vue';
import { computed, nextTick, onScopeDispose, shallowRef, toRef, watch } from 'vue';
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

const shakeActive = shallowRef(false);
let shakeTimerId: ReturnType<typeof setTimeout> | null = null;

watch(
  () => guess.rejectedFeedback.value,
  async (feedback) => {
    if (!feedback) {
      return;
    }
    shakeActive.value = false;
    await nextTick();
    shakeActive.value = true;
    if (shakeTimerId !== null) {
      clearTimeout(shakeTimerId);
    }
    shakeTimerId = setTimeout(() => {
      shakeActive.value = false;
      shakeTimerId = null;
    }, 320);
  },
);

onScopeDispose(() => {
  if (shakeTimerId !== null) {
    clearTimeout(shakeTimerId);
  }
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
  <div
    v-if="status === RoomStatus.Paused"
    class="ms-alert ms-alert-warning mb-0 font-semibold flex items-center gap-2"
    role="status"
    aria-live="polite"
  >
    <PauseCircle :size="18" class="shrink-0" aria-hidden="true" />
    <span>Round paused — waiting for host audio to resume.</span>
  </div>

  <section class="ms-card p-2.5 sm:p-3.5 md:p-5 flex flex-col gap-2.5 md:gap-3">
    <div class="flex justify-between items-center gap-2">
      <span class="text-xs uppercase text-ink-muted font-semibold tracking-wider">
        <span class="hidden sm:inline">Guess Title &amp; Artist (Any Order)</span>
        <span class="sm:hidden">Title &amp; Artist</span>
      </span>
      <span class="font-bold cp-mono text-white">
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

    <div class="flex flex-col gap-3 md:gap-4">
      <div v-if="currentTitleMask.trim().length > 0">
        <div class="flex justify-between items-center mb-1.5 gap-2">
          <span class="cp-poster text-base sm:text-lg text-white tracking-wider">Title</span>
          <span v-if="hasSolvedTitle" class="ms-badge ms-badge-success">
            <Check :size="13" aria-hidden="true" />
            <span>Solved</span>
            <template v-if="personalOutcome?.titleSolve">
              +{{ personalOutcome.titleSolve.pointsAwarded }} pts (#{{
                personalOutcome.titleSolve.rankInRound
              }})
            </template>
          </span>
        </div>
        <RevealBoard
          :mask="currentTitleMask"
          variant="title"
          label="Song title reveal board"
          :is-paused="status === RoomStatus.Paused"
          :solved="hasSolvedTitle"
        />
      </div>

      <div v-if="currentArtistMask.trim().length > 0">
        <div class="flex justify-between items-center mb-1.5 gap-2">
          <span class="cp-poster text-base sm:text-lg text-white tracking-wider">Artist</span>
          <span v-if="hasSolvedArtist" class="ms-badge ms-badge-success">
            <Check :size="13" aria-hidden="true" />
            <span>Solved</span>
            <template v-if="personalOutcome?.artistSolve">
              +{{ personalOutcome.artistSolve.pointsAwarded }} pts (#{{
                personalOutcome.artistSolve.rankInRound
              }})
            </template>
          </span>
        </div>
        <RevealBoard
          :mask="currentArtistMask"
          variant="artist"
          label="Artist reveal board"
          :is-paused="status === RoomStatus.Paused"
          :solved="hasSolvedArtist"
        />
      </div>
    </div>

    <div
      v-if="hasSolvedCurrentSong"
      class="ms-alert ms-alert-success mb-0 py-2 px-3 flex justify-between items-center flex-wrap gap-2"
      role="status"
      aria-live="polite"
    >
      <div>
        <div class="font-bold text-base md:text-lg flex items-center gap-2">
          <CheckCircle2 :size="18" aria-hidden="true" />
          <span>Nailed both Title &amp; Artist!</span>
        </div>
        <div v-if="personalOutcome" class="text-xs">
          Song points: <strong>+{{ personalOutcome.pointsAwarded }} pts</strong>
        </div>
      </div>
      <div v-if="personalOutcome" class="text-right">
        <div class="text-lg md:text-xl font-bold">+{{ personalOutcome.pointsAwarded }} pts</div>
        <div class="text-xs">Total: {{ personalOutcome.totalScore.toLocaleString() }} pts</div>
      </div>
    </div>

    <div
      v-else-if="hasPassedCurrentSong"
      class="ms-alert bg-white/5 border-white/15 text-ink mb-0 py-2 px-3 flex justify-between items-center flex-wrap gap-2"
      data-testid="player-passed-banner"
    >
      <div>
        <div class="font-bold flex items-center gap-2">
          <SkipForward :size="18" aria-hidden="true" />
          <span>You gave up on this song</span>
        </div>
        <div class="text-xs text-ink-muted">
          <template v-if="personalOutcome">
            Keeping earned partial points: <strong>+{{ personalOutcome.pointsAwarded }} pts</strong>
          </template>
          <template v-else>Waiting for other players to finish...</template>
        </div>
      </div>
    </div>

    <form v-else class="ms-guess-dock flex flex-col gap-2" @submit.prevent="guess.submitGuess">
      <div class="flex items-stretch" :class="{ 'cp-shake-error': shakeActive }">
        <input
          v-model="guess.guessInput.value"
          type="text"
          autocomplete="off"
          autocapitalize="none"
          autocorrect="off"
          spellcheck="false"
          enterkeyhint="send"
          :placeholder="guessPlaceholder"
          class="ms-input ms-input-lg rounded-r-none border-r-0 flex-1 min-w-0"
          :disabled="status !== RoomStatus.Playing"
          data-testid="player-guess-input"
        />
        <button
          type="submit"
          class="cp-btn-accent cp-poster text-lg tracking-wider rounded-l-none px-5 md:px-6 ms-touch-target shrink-0"
          :disabled="!guess.canSubmitGuess.value"
          data-testid="player-guess-submit"
        >
          <span v-if="guess.submittingGuess.value" class="ms-spinner w-4 h-4"></span>
          <span v-else>Guess</span>
        </button>
      </div>

      <div v-if="guess.cooldownRemainingMs.value > 0" class="flex flex-col gap-1">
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
        <div class="text-xs text-danger font-semibold">
          Cooldown: {{ (guess.cooldownRemainingMs.value / 1000).toFixed(1) }}s
        </div>
      </div>

      <div
        v-if="guess.rejectedFeedback.value"
        class="text-danger text-xs font-semibold flex items-center gap-1"
        role="alert"
        aria-live="assertive"
      >
        <XCircle :size="14" class="shrink-0" aria-hidden="true" />
        <span>{{ rejectedMessage }}</span>
      </div>

      <div v-if="allowPlayerPass" class="flex justify-end">
        <button
          type="button"
          class="ms-btn ms-btn-sm ms-btn-ghost ms-touch-target px-3"
          :disabled="status !== RoomStatus.Playing"
          data-testid="player-pass-button"
          @click="emit('pass')"
        >
          <SkipForward :size="14" aria-hidden="true" />
          <span>Give Up</span>
        </button>
      </div>
    </form>
  </section>
</template>

<style scoped>
@keyframes cpWrongShake {
  0%,
  100% {
    transform: translateX(0);
  }
  20% {
    transform: translateX(-7px);
  }
  45% {
    transform: translateX(6px);
  }
  70% {
    transform: translateX(-4px);
  }
  85% {
    transform: translateX(2px);
  }
}

.ms-cooldown-track {
  height: 0.38rem;
  border-radius: 999px;
  background-color: rgb(255 255 255 / 0.1);
  overflow: hidden;
}

.ms-cooldown-fill {
  width: 100%;
  height: 100%;
  background-color: var(--color-danger);
  transform-origin: left center;
  will-change: transform;
}

@media (prefers-reduced-motion: no-preference) {
  .ms-cooldown-fill {
    transition: transform 80ms linear;
  }

  .cp-shake-error {
    animation: cpWrongShake 280ms ease-out;
  }
}
</style>
