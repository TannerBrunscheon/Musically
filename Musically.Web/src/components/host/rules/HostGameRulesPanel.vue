<script setup lang="ts">
import { computed, ref, watch } from 'vue';
import HostRaffleRulesSection from '@/components/host/rules/HostRaffleRulesSection.vue';
import HostThemeRulesSection from '@/components/host/rules/HostThemeRulesSection.vue';
import InfoTooltip from '@/components/shared/InfoTooltip.vue';
import {
  DEFAULT_THEME_RULES,
  EndSongEarlyMode,
  GameRulesPreset,
  RequiredTargets,
  RevealOrder,
  RevealTargetMode,
  type RoomOptionsDto,
  ScoringMode,
  ShowWordStructure,
  TypoTolerance,
  type UpdateRoomOptionsInputDto,
} from '@/types/game';
import {
  cloneRoomOptions,
  DECAY_CURVE_OPTIONS,
  detectGameRulesPreset,
  GAME_RULES_PRESETS,
  getDecayCurveDescription,
  getGameRulesPresetLabel,
} from '@/utils/gameRulePresets';

const props = withDefaults(
  defineProps<{
    modelValue: RoomOptionsDto;
    locked?: boolean;
    busy?: boolean;
    showSaveButton?: boolean;
  }>(),
  {
    locked: false,
    busy: false,
    showSaveButton: false,
  },
);

const emit = defineEmits<{
  'update:modelValue': [value: RoomOptionsDto];
  'apply-preset': [options: RoomOptionsDto];
  save: [patch: UpdateRoomOptionsInputDto];
}>();

const localOptions = ref<RoomOptionsDto>(cloneRoomOptions(props.modelValue));

watch(
  () => props.modelValue,
  (next) => {
    localOptions.value = cloneRoomOptions(next);
  },
  { deep: true },
);

const activePreset = computed(() => detectGameRulesPreset(localOptions.value));
const activePresetLabel = computed(() => getGameRulesPresetLabel(activePreset.value));
const isDisabled = computed(() => props.locked || props.busy);

const activeDecayDescription = computed(() =>
  getDecayCurveDescription(localOptions.value.scoring.decayCurve),
);

const isDirty = computed(() => {
  const a = localOptions.value;
  const b = props.modelValue;
  return (
    JSON.stringify(a.scoring) !== JSON.stringify(b.scoring) ||
    JSON.stringify(a.reveals) !== JSON.stringify(b.reveals) ||
    JSON.stringify(a.matching) !== JSON.stringify(b.matching) ||
    JSON.stringify(a.pacing) !== JSON.stringify(b.pacing) ||
    JSON.stringify(a.raffles) !== JSON.stringify(b.raffles) ||
    JSON.stringify(a.theme) !== JSON.stringify(b.theme)
  );
});

function emitDraft(next: RoomOptionsDto): void {
  localOptions.value = next;
  emit('update:modelValue', cloneRoomOptions(next));
}

function selectPreset(preset: GameRulesPreset): void {
  if (isDisabled.value) {
    return;
  }
  const found = GAME_RULES_PRESETS.find((p) => p.preset === preset);
  if (!found) {
    return;
  }
  const next = cloneRoomOptions(found.options);
  emitDraft(next);
  emit('apply-preset', cloneRoomOptions(next));
}

function updateScoring(patch: Partial<RoomOptionsDto['scoring']>): void {
  emitDraft({
    ...localOptions.value,
    scoring: { ...localOptions.value.scoring, ...patch },
  });
}

function updateReveals(patch: Partial<RoomOptionsDto['reveals']>): void {
  emitDraft({
    ...localOptions.value,
    reveals: { ...localOptions.value.reveals, ...patch },
  });
}

function updateMatching(patch: Partial<RoomOptionsDto['matching']>): void {
  emitDraft({
    ...localOptions.value,
    matching: { ...localOptions.value.matching, ...patch },
  });
}

function toggleMaxGuessesUnlimited(event: Event): void {
  const checked = (event.target as HTMLInputElement).checked;
  updateMatching({ maxGuessesPerSong: checked ? null : 3 });
}

function updatePacing(patch: Partial<RoomOptionsDto['pacing']>): void {
  emitDraft({
    ...localOptions.value,
    pacing: { ...localOptions.value.pacing, ...patch },
  });
}

function handleSave(): void {
  if (isDisabled.value || !isDirty.value) {
    return;
  }
  emit('save', {
    scoring: { ...localOptions.value.scoring },
    reveals: { ...localOptions.value.reveals },
    matching: { ...localOptions.value.matching },
    pacing: { ...localOptions.value.pacing },
    raffles: localOptions.value.raffles
      ? {
          enabled: localOptions.value.raffles.enabled,
          rules: (localOptions.value.raffles.rules ?? []).map((r) => ({ ...r })),
        }
      : null,
    theme: localOptions.value.theme ? { ...localOptions.value.theme } : null,
  });
}

defineExpose({
  activePreset,
  activePresetLabel,
  selectPreset,
  isDirty,
});
</script>

<template>
  <div class="d-flex flex-column gap-4">
    <!-- Presets Header -->
    <section class="ms-card p-4" aria-labelledby="game-rules-presets-heading">
      <div class="d-flex justify-content-between align-items-center flex-wrap gap-2 mb-3">
        <div>
          <h2 id="game-rules-presets-heading" class="h5 fw-bold mb-1">
            <i class="bi bi-sliders2-vertical me-2 text-warning"></i>Game Rules
          </h2>
          <p class="small text-secondary mb-0">
            Configure once game-wide. Pick a preset or customize any rule below.
          </p>
        </div>
        <div class="d-flex align-items-center gap-2 flex-wrap">
          <span
            class="badge px-2 py-1"
            :class="
              activePreset === GameRulesPreset.Custom
                ? 'bg-warning text-dark'
                : 'bg-dark border border-warning text-warning'
            "
            data-testid="active-preset-badge"
          >
            Preset: {{ activePresetLabel }}
          </span>
          <span
            v-if="locked"
            class="badge px-2 py-1 bg-secondary bg-opacity-25 text-light border border-secondary"
          >
            <i class="bi bi-lock-fill me-1"></i>Locked once Round 1 begins
          </span>
        </div>
      </div>

      <div class="row g-2" :class="{ 'opacity-75': locked }">
        <div v-for="def in GAME_RULES_PRESETS" :key="def.preset" class="col-12 col-md-6">
          <button
            type="button"
            class="ms-choice-card w-100 h-100 text-start"
            :class="{ 'ms-choice-card--active': activePreset === def.preset }"
            :aria-pressed="activePreset === def.preset"
            :disabled="isDisabled"
            :data-testid="`preset-card-${def.preset}`"
            @click="selectPreset(def.preset)"
          >
            <span class="d-flex justify-content-between align-items-center gap-2 mb-1">
              <span class="fw-semibold">{{ def.label }}</span>
              <i
                class="bi"
                :class="
                  activePreset === def.preset
                    ? 'bi-check-circle-fill text-warning'
                    : 'bi-circle text-secondary'
                "
              ></i>
            </span>
            <span class="small text-secondary d-block">{{ def.description }}</span>
          </button>
        </div>
      </div>
    </section>

    <!-- Rule Groups -->
    <div class="row g-3" :class="{ 'opacity-75': locked }">
      <!-- Scoring -->
      <div class="col-12 col-lg-6">
        <section class="ms-card p-3 p-md-4 h-100 d-flex flex-column gap-3">
          <h3 class="h6 fw-bold mb-0 text-warning">
            <i class="bi bi-trophy me-1"></i>Scoring
          </h3>

          <div class="row g-2">
            <div class="col-12">
              <label class="form-label small text-secondary fw-semibold mb-1">
                Rollup Mode
                <InfoTooltip label="Rollup Mode" text="Absolute adds up all round points directly. Relative awards the round winner a fixed target score and scales everyone else proportionally." />
              </label>
              <select
                class="form-select form-select-sm bg-dark text-light border-secondary"
                :value="localOptions.scoring.scoringMode"
                :disabled="isDisabled"
                @change="updateScoring({ scoringMode: Number(($event.target as HTMLSelectElement).value) as ScoringMode })"
              >
                <option :value="ScoringMode.Absolute">Absolute (sum round points)</option>
                <option :value="ScoringMode.Relative">Relative (round winners earn target pts)</option>
              </select>
            </div>

            <div class="col-12">
              <label class="form-label small text-secondary fw-semibold mb-1">
                Point Drop Curve
                <InfoTooltip label="Point Drop Curve" text="Controls how quickly available points shrink as the song plays." />
              </label>
              <select
                class="form-select form-select-sm bg-dark text-light border-secondary"
                :value="localOptions.scoring.decayCurve"
                :disabled="isDisabled"
                @change="updateScoring({ decayCurve: Number(($event.target as HTMLSelectElement).value) })"
              >
                <option v-for="curve in DECAY_CURVE_OPTIONS" :key="curve.value" :value="curve.value">
                  {{ curve.label }}
                </option>
              </select>
              <div class="small text-secondary mt-1">{{ activeDecayDescription }}</div>
            </div>

            <div class="col-6">
              <label class="form-label small text-secondary mb-1">
                Max Points / Song
                <InfoTooltip label="Max Points / Song" text="Highest possible points for solving a song immediately at the start." />
              </label>
              <input
                type="number"
                class="form-control form-control-sm bg-dark text-light border-secondary"
                min="100"
                max="10000"
                step="50"
                :value="localOptions.scoring.maxSongPoints"
                :disabled="isDisabled"
                @input="updateScoring({ maxSongPoints: Number(($event.target as HTMLInputElement).value) })"
              />
            </div>

            <div class="col-6">
              <label class="form-label small text-secondary mb-1">
                Min Floor Points
                <InfoTooltip label="Min Floor Points" text="Lowest points a correct guess can earn near the end of a song. Set to 0 to allow zero-point late solves." />
              </label>
              <input
                type="number"
                class="form-control form-control-sm bg-dark text-light border-secondary"
                min="0"
                :max="localOptions.scoring.maxSongPoints"
                step="25"
                :value="localOptions.scoring.minFloorPoints"
                :disabled="isDisabled"
                @input="updateScoring({ minFloorPoints: Number(($event.target as HTMLInputElement).value) })"
              />
            </div>

            <div class="col-6">
              <label class="form-label small text-secondary mb-1">
                Title Share (%)
                <InfoTooltip label="Title Share" text="How points split between song title and artist when both are required. 50% splits evenly. Ignored in single-target modes." />
              </label>
              <input
                type="number"
                class="form-control form-control-sm bg-dark text-light border-secondary"
                min="0"
                max="100"
                step="5"
                :value="localOptions.scoring.titlePointSharePercent"
                :disabled="isDisabled"
                @input="updateScoring({ titlePointSharePercent: Number(($event.target as HTMLInputElement).value) })"
              />
            </div>

            <div class="col-6">
              <label class="form-label small text-secondary mb-1">
                Wrong Guess Penalty
                <InfoTooltip label="Wrong Guess Penalty" text="Points subtracted each time a player submits a wrong guess. Player totals never drop below 0." />
              </label>
              <input
                type="number"
                class="form-control form-control-sm bg-dark text-light border-secondary"
                min="0"
                max="1000"
                step="10"
                :value="localOptions.scoring.wrongGuessPenalty"
                :disabled="isDisabled"
                @input="updateScoring({ wrongGuessPenalty: Number(($event.target as HTMLInputElement).value) })"
              />
            </div>

            <div v-if="localOptions.scoring.scoringMode === ScoringMode.Relative" class="col-12">
              <label class="form-label small text-secondary mb-1">
                Round Winner Points
                <InfoTooltip label="Round Winner Points" text="In Relative mode, whoever wins a round earns this many Game points (default 1,000). Everyone else earns a proportional share." />
              </label>
              <input
                type="number"
                class="form-control form-control-sm bg-dark text-light border-secondary"
                min="100"
                max="10000"
                step="100"
                :value="localOptions.scoring.relativeRoundTargetPoints"
                :disabled="isDisabled"
                @input="updateScoring({ relativeRoundTargetPoints: Number(($event.target as HTMLInputElement).value) })"
              />
            </div>
          </div>
        </section>
      </div>

      <!-- Letter Reveals -->
      <div class="col-12 col-lg-6">
        <section class="ms-card p-3 p-md-4 h-100 d-flex flex-column gap-3">
          <h3 class="h6 fw-bold mb-0 text-info">
            <i class="bi bi-fonts me-1"></i>Letter Reveals
          </h3>

          <div class="row g-2">
            <div class="col-6">
              <label class="form-label small text-secondary mb-1">
                Max Reveal (%)
                <InfoTooltip label="Max Reveal" text="Maximum share of letters that will ever be shown before the song ends. Set to 0% for audio-only mode with no hints." />
              </label>
              <input
                type="number"
                class="form-control form-control-sm bg-dark text-light border-secondary"
                min="0"
                max="100"
                step="5"
                :value="localOptions.reveals.maxRevealPercent"
                :disabled="isDisabled"
                @input="updateReveals({ maxRevealPercent: Number(($event.target as HTMLInputElement).value) })"
              />
            </div>

            <div class="col-6">
              <div class="d-flex justify-content-between align-items-center mb-1 gap-2">
                <label class="form-label small text-secondary mb-0">
                  Start Delay (s)
                  <InfoTooltip label="Start Delay" text="Seconds to wait after the song starts before revealing the first letter. Check Off to reveal letters immediately at 0s." />
                </label>
                <div class="form-check form-check-inline mb-0 me-0">
                  <input
                    id="ruleStartDelayOff"
                    class="form-check-input"
                    type="checkbox"
                    :checked="localOptions.reveals.initialSilenceSeconds === 0"
                    :disabled="isDisabled"
                    @change="updateReveals({ initialSilenceSeconds: ($event.target as HTMLInputElement).checked ? 0 : 8 })"
                  />
                  <label class="form-check-label small text-secondary" for="ruleStartDelayOff">
                    Off
                  </label>
                </div>
              </div>
              <input
                v-if="localOptions.reveals.initialSilenceSeconds > 0"
                type="number"
                class="form-control form-control-sm bg-dark text-light border-secondary"
                min="1"
                max="60"
                step="1"
                :value="localOptions.reveals.initialSilenceSeconds"
                :disabled="isDisabled"
                @input="updateReveals({ initialSilenceSeconds: Math.max(1, Math.min(60, Number(($event.target as HTMLInputElement).value) || 1)) })"
              />
              <div
                v-else
                class="form-control form-control-sm bg-dark text-secondary border-secondary opacity-75"
              >
                0s &mdash; Reveal immediately
              </div>
            </div>

            <div class="col-12">
              <label class="form-label small text-secondary mb-1">
                Final Reveal Buffer (s)
                <InfoTooltip label="Final Reveal Buffer" text="Seconds before the song ends when the final scheduled letter finishes revealing." />
              </label>
              <input
                type="number"
                class="form-control form-control-sm bg-dark text-light border-secondary"
                min="0"
                max="30"
                step="1"
                :value="localOptions.reveals.finalRevealBufferSeconds"
                :disabled="isDisabled"
                @input="updateReveals({ finalRevealBufferSeconds: Number(($event.target as HTMLInputElement).value) })"
              />
            </div>

            <div class="col-12">
              <label class="form-label small text-secondary mb-1">
                Reveal Order
                <InfoTooltip label="Reveal Order" text="Chooses which letters appear first: rare letters, common letters, random order, first letters of words, or left to right." />
              </label>
              <select
                class="form-select form-select-sm bg-dark text-light border-secondary"
                :value="localOptions.reveals.revealOrder"
                :disabled="isDisabled"
                @change="updateReveals({ revealOrder: Number(($event.target as HTMLSelectElement).value) as RevealOrder })"
              >
                <option :value="RevealOrder.RareFirst">Rare letters first</option>
                <option :value="RevealOrder.CommonFirst">Common letters first</option>
                <option :value="RevealOrder.Random">Random</option>
                <option :value="RevealOrder.WordStartsFirst">Word starts first</option>
                <option :value="RevealOrder.LeftToRight">Left to right</option>
              </select>
            </div>

            <div class="col-6">
              <label class="form-label small text-secondary mb-1">
                Target Mode
                <InfoTooltip label="Target Mode" text="Controls which line(s) receive letter hints: one shared pool across Title and Artist, balanced separate pools, Title hints only, or Artist hints only." />
              </label>
              <select
                class="form-select form-select-sm bg-dark text-light border-secondary"
                :value="localOptions.reveals.revealTargetMode"
                :disabled="isDisabled"
                @change="updateReveals({ revealTargetMode: Number(($event.target as HTMLSelectElement).value) as RevealTargetMode })"
              >
                <option :value="RevealTargetMode.SharedBag">Shared bag</option>
                <option :value="RevealTargetMode.SeparateBalancedPools">Balanced pools</option>
                <option :value="RevealTargetMode.TitleOnly">Title only</option>
                <option :value="RevealTargetMode.ArtistOnly">Artist only</option>
              </select>
            </div>

            <div class="col-6">
              <label class="form-label small text-secondary mb-1">
                Word Structure
                <InfoTooltip label="Word Structure" text="Controls whether blanks show spaces and punctuation, spaces only for word lengths, or hide word breaks completely." />
              </label>
              <select
                class="form-select form-select-sm bg-dark text-light border-secondary"
                :value="localOptions.reveals.showWordStructure"
                :disabled="isDisabled"
                @change="updateReveals({ showWordStructure: Number(($event.target as HTMLSelectElement).value) as ShowWordStructure })"
              >
                <option :value="ShowWordStructure.SpacesAndPunctuation">Spaces &amp; punctuation</option>
                <option :value="ShowWordStructure.WordLengthsOnly">Word lengths only</option>
                <option :value="ShowWordStructure.HiddenBoundaries">Hidden boundaries</option>
              </select>
            </div>
          </div>
        </section>
      </div>

      <!-- Guessing & Matching -->
      <div class="col-12 col-lg-6">
        <section class="ms-card p-3 p-md-4 h-100 d-flex flex-column gap-3">
          <h3 class="h6 fw-bold mb-0 text-success">
            <i class="bi bi-check2-square me-1"></i>Guessing &amp; Matching
          </h3>

          <div class="row g-2">
            <div class="col-6">
              <label class="form-label small text-secondary mb-1">
                Required Targets
                <InfoTooltip label="Required Targets" text="What players must guess: both Title and Artist, Title only, Artist only, or either one for full points. Single-target modes hide the other line until summary." />
              </label>
              <select
                class="form-select form-select-sm bg-dark text-light border-secondary"
                :value="localOptions.matching.requiredTargets"
                :disabled="isDisabled"
                @change="updateMatching({ requiredTargets: Number(($event.target as HTMLSelectElement).value) as RequiredTargets })"
              >
                <option :value="RequiredTargets.TitleAndArtist">Title &amp; Artist</option>
                <option :value="RequiredTargets.TitleOnly">Title only</option>
                <option :value="RequiredTargets.ArtistOnly">Artist only</option>
                <option :value="RequiredTargets.TitleOrArtist">Title or Artist</option>
              </select>
            </div>

            <div class="col-6">
              <label class="form-label small text-secondary mb-1">
                Typo Tolerance
                <InfoTooltip label="Typo Tolerance" text="How forgiving spelling checks are: Strict requires exact matches, Standard allows small typos, Forgiving allows extra typos." />
              </label>
              <select
                class="form-select form-select-sm bg-dark text-light border-secondary"
                :value="localOptions.matching.typoTolerance"
                :disabled="isDisabled"
                @change="updateMatching({ typoTolerance: Number(($event.target as HTMLSelectElement).value) as TypoTolerance })"
              >
                <option :value="TypoTolerance.Strict">Strict (exact)</option>
                <option :value="TypoTolerance.Standard">Standard</option>
                <option :value="TypoTolerance.Forgiving">Forgiving</option>
              </select>
            </div>

            <div class="col-6">
              <label class="form-label small text-secondary mb-1">
                Wrong Cooldown (ms)
                <InfoTooltip label="Wrong Cooldown" text="Pause before a player can guess again after a wrong answer, in milliseconds. Set to 0 for no wait." />
              </label>
              <input
                type="number"
                class="form-control form-control-sm bg-dark text-light border-secondary"
                min="0"
                max="10000"
                step="250"
                :value="localOptions.matching.wrongGuessCooldownMs"
                :disabled="isDisabled"
                @input="updateMatching({ wrongGuessCooldownMs: Number(($event.target as HTMLInputElement).value) })"
              />
            </div>

            <div class="col-6">
              <div class="d-flex justify-content-between align-items-center mb-1 gap-2">
                <label class="form-label small text-secondary mb-0">
                  Max Guesses / Song
                  <InfoTooltip label="Max Guesses / Song" text="Limits total wrong/submitted attempts per song. Turn off Unlimited to cap guesses; locked-out players count as finished for early end." />
                </label>
                <div class="form-check form-check-inline mb-0 me-0">
                  <input
                    id="ruleMaxGuessesUnlimited"
                    class="form-check-input"
                    type="checkbox"
                    :checked="localOptions.matching.maxGuessesPerSong === null"
                    :disabled="isDisabled"
                    @change="toggleMaxGuessesUnlimited"
                  />
                  <label class="form-check-label small text-secondary" for="ruleMaxGuessesUnlimited">
                    Unlimited
                  </label>
                </div>
              </div>
              <input
                v-if="localOptions.matching.maxGuessesPerSong !== null"
                type="number"
                class="form-control form-control-sm bg-dark text-light border-secondary"
                min="1"
                max="50"
                :value="localOptions.matching.maxGuessesPerSong"
                :disabled="isDisabled"
                @input="updateMatching({ maxGuessesPerSong: Math.max(1, Math.min(50, Number(($event.target as HTMLInputElement).value) || 1)) })"
              />
              <div
                v-else
                class="form-control form-control-sm bg-dark text-secondary border-secondary opacity-75"
              >
                &infin; Unlimited guesses
              </div>
            </div>

            <div class="col-12 d-flex flex-column gap-2 mt-1">
              <div class="form-check form-switch mb-0">
                <input
                  id="ruleIgnoreLeadingThe"
                  class="form-check-input"
                  type="checkbox"
                  role="switch"
                  :checked="localOptions.matching.ignoreLeadingThe"
                  :disabled="isDisabled"
                  @change="updateMatching({ ignoreLeadingThe: ($event.target as HTMLInputElement).checked })"
                />
                <label class="form-check-label small" for="ruleIgnoreLeadingThe">
                  Ignore leading "The"
                  <InfoTooltip label="Ignore leading The" text="Accepts answers with or without a starting 'The' (e.g. 'Beatles' matches 'The Beatles')." />
                </label>
              </div>
              <div class="form-check form-switch mb-0">
                <input
                  id="ruleAllowAmpersandSwap"
                  class="form-check-input"
                  type="checkbox"
                  role="switch"
                  :checked="localOptions.matching.allowAmpersandSwap"
                  :disabled="isDisabled"
                  @change="updateMatching({ allowAmpersandSwap: ($event.target as HTMLInputElement).checked })"
                />
                <label class="form-check-label small" for="ruleAllowAmpersandSwap">
                  Allow "&amp;" / "and" swap
                  <InfoTooltip label="Allow & / and swap" text="Treats '&' and 'and' as interchangeable in guesses." />
                </label>
              </div>
              <div class="form-check form-switch mb-0">
                <input
                  id="ruleRequireFeaturedArtist"
                  class="form-check-input"
                  type="checkbox"
                  role="switch"
                  :checked="localOptions.matching.requireFeaturedArtist"
                  :disabled="isDisabled"
                  @change="updateMatching({ requireFeaturedArtist: ($event.target as HTMLInputElement).checked })"
                />
                <label class="form-check-label small" for="ruleRequireFeaturedArtist">
                  Require featured artists
                  <InfoTooltip label="Require featured artists" text="When on, players must include featured or collaborating artists (e.g. 'Daft Punk feat. Pharrell'). When off, naming any individually credited artist counts." />
                </label>
              </div>
              <div class="form-check form-switch mb-0">
                <input
                  id="ruleStripEditionTags"
                  class="form-check-input"
                  type="checkbox"
                  role="switch"
                  :checked="localOptions.matching.stripEditionTags"
                  :disabled="isDisabled"
                  @change="updateMatching({ stripEditionTags: ($event.target as HTMLInputElement).checked })"
                />
                <label class="form-check-label small" for="ruleStripEditionTags">
                  Strip edition tags (Remastered, Live, etc.)
                  <InfoTooltip label="Strip edition tags" text="Removes trailing tags like '(Remastered)' or '- Radio Edit' so players don't have to type them." />
                </label>
              </div>
            </div>
          </div>
        </section>
      </div>

      <!-- Pacing & Visibility -->
      <div class="col-12 col-lg-6">
        <section class="ms-card p-3 p-md-4 h-100 d-flex flex-column gap-3">
          <h3 class="h6 fw-bold mb-0 text-light">
            <i class="bi bi-speedometer2 me-1"></i>Pacing &amp; Visibility
          </h3>

          <div class="row g-2">
            <div class="col-7">
              <label class="form-label small text-secondary mb-1">
                End Song Early
                <InfoTooltip label="End Song Early" text="Ends the song before playback finishes once enough players are done (solved, passed, or out of guesses)." />
              </label>
              <select
                class="form-select form-select-sm bg-dark text-light border-secondary"
                :value="localOptions.pacing.endSongEarlyMode"
                :disabled="isDisabled"
                @change="updatePacing({ endSongEarlyMode: Number(($event.target as HTMLSelectElement).value) as EndSongEarlyMode })"
              >
                <option :value="EndSongEarlyMode.Off">Off (play full track)</option>
                <option :value="EndSongEarlyMode.AllSolved">When all players finish</option>
                <option :value="EndSongEarlyMode.PercentSolved">% of players finished</option>
                <option :value="EndSongEarlyMode.FirstNSolvers">First N solvers</option>
              </select>
            </div>

            <div class="col-5">
              <label class="form-label small text-secondary mb-1">
                Threshold
                <InfoTooltip label="Threshold" text="Percent of players (for % mode) or number of solvers (for First N mode) needed to end the song early." />
              </label>
              <input
                type="number"
                class="form-control form-control-sm bg-dark text-light border-secondary"
                min="1"
                max="100"
                :value="localOptions.pacing.endSongEarlyThreshold"
                :disabled="
                  isDisabled ||
                  localOptions.pacing.endSongEarlyMode === EndSongEarlyMode.Off ||
                  localOptions.pacing.endSongEarlyMode === EndSongEarlyMode.AllSolved
                "
                @input="updatePacing({ endSongEarlyThreshold: Number(($event.target as HTMLInputElement).value) })"
              />
            </div>

            <div class="col-12 d-flex flex-column gap-2 mt-1">
              <div class="form-check form-switch mb-0">
                <input
                  id="ruleAllowPlayerPass"
                  class="form-check-input"
                  type="checkbox"
                  role="switch"
                  :checked="localOptions.pacing.allowPlayerPass"
                  :disabled="isDisabled"
                  @change="updatePacing({ allowPlayerPass: ($event.target as HTMLInputElement).checked })"
                />
                <label class="form-check-label small" for="ruleAllowPlayerPass">
                  Allow Give Up button
                  <InfoTooltip label="Allow Give Up" text="Shows a Give Up button on player phones so stuck players can forfeit the rest of the song while keeping any partial points." />
                </label>
              </div>
              <div class="form-check form-switch mb-0">
                <input
                  id="ruleLockRoomAfterStart"
                  class="form-check-input"
                  type="checkbox"
                  role="switch"
                  :checked="localOptions.pacing.lockRoomAfterStart"
                  :disabled="isDisabled"
                  @change="updatePacing({ lockRoomAfterStart: ($event.target as HTMLInputElement).checked })"
                />
                <label class="form-check-label small" for="ruleLockRoomAfterStart">
                  Lock room to new players after start
                  <InfoTooltip label="Lock room after start" text="Blocks new players from joining once Round 1 begins. Already-joined players can still reconnect." />
                </label>
              </div>
              <div class="form-check form-switch mb-0">
                <input
                  id="ruleHideLiveScores"
                  class="form-check-input"
                  type="checkbox"
                  role="switch"
                  :checked="localOptions.pacing.hideLiveScoresUntilSummary"
                  :disabled="isDisabled"
                  @change="updatePacing({ hideLiveScoresUntilSummary: ($event.target as HTMLInputElement).checked })"
                />
                <label class="form-check-label small" for="ruleHideLiveScores">
                  Hide standings until Round Summary
                  <InfoTooltip label="Hide standings until Round Summary" text="Keeps room standings hidden after each individual song and reveals them only at Round Summary and Final Standings." />
                </label>
              </div>
              <div class="form-check form-switch mb-0">
                <input
                  id="ruleShowStageSolvers"
                  class="form-check-input"
                  type="checkbox"
                  role="switch"
                  :checked="localOptions.pacing.showStageSolvers"
                  :disabled="isDisabled"
                  @change="updatePacing({ showStageSolvers: ($event.target as HTMLInputElement).checked })"
                />
                <label class="form-check-label small" for="ruleShowStageSolvers">
                  Show solver names/counts on Stage
                  <InfoTooltip label="Show solver names/counts on Stage" text="Shows who has solved and solver counts on the big-screen Stage Display during active play." />
                </label>
              </div>
            </div>
          </div>
        </section>
      </div>
    </div>

    <HostRaffleRulesSection
      :model-value="localOptions.raffles"
      :disabled="isDisabled"
      @update:model-value="emitDraft({ ...localOptions, raffles: $event })"
    />

    <HostThemeRulesSection
      :model-value="localOptions.theme ?? DEFAULT_THEME_RULES"
      :locked="locked"
      :disabled="busy"
      :raffles-enabled="localOptions.raffles?.enabled !== false"
      @update:model-value="emitDraft({ ...localOptions, theme: $event })"
    />

    <div v-if="showSaveButton && !locked && isDirty" class="d-flex justify-content-end">
      <button
        type="button"
        class="btn btn-warning fw-bold text-dark px-4"
        :disabled="busy"
        @click="handleSave"
      >
        <span v-if="busy" class="spinner-border spinner-border-sm me-2"></span>
        Save Game Rules
      </button>
    </div>
  </div>
</template>
