<script setup lang="ts">
import {
  CheckCircle2,
  CheckSquare,
  ChevronDown,
  Circle,
  Gauge,
  Lock,
  RotateCcw,
  SlidersVertical,
} from '@lucide/vue';
import { computed, ref, watch } from 'vue';
import HostRaffleRulesSection from '@/components/host/rules/HostRaffleRulesSection.vue';
import HostRevealRulesCard from '@/components/host/rules/HostRevealRulesCard.vue';
import HostScoringRulesCard from '@/components/host/rules/HostScoringRulesCard.vue';
import HostThemeRulesSection from '@/components/host/rules/HostThemeRulesSection.vue';
import InfoTooltip from '@/components/shared/InfoTooltip.vue';
import SegmentedControl, { type SegmentedOption } from '@/components/shared/SegmentedControl.vue';
import UnsavedChangesBar from '@/components/shared/UnsavedChangesBar.vue';
import {
  DEFAULT_THEME_RULES,
  EndSongEarlyMode,
  GameRulesPreset,
  RequiredTargets,
  type RoomOptionsDto,
  ScoringMode,
  TypoTolerance,
  type UpdateRoomOptionsInputDto,
} from '@/types/game';
import {
  clampSongDurationSeconds,
  cloneRoomOptions,
  detectGameRulesPreset,
  GAME_RULES_PRESETS,
  getGameRulesPresetLabel,
  MAX_SONG_DURATION_SECONDS,
  MIN_SONG_DURATION_SECONDS,
  SONG_DURATION_PRESET_SECONDS,
} from '@/utils/gameRulePresets';
import { countAdvancedTweaksFromPreset } from '@/utils/ruleVisualizers';

const props = withDefaults(
  defineProps<{
    modelValue: RoomOptionsDto;
    locked?: boolean;
    busy?: boolean;
    showSaveButton?: boolean;
    heading?: string;
    subtitle?: string;
  }>(),
  {
    locked: false,
    busy: false,
    showSaveButton: false,
    heading: 'Game Rules',
    subtitle: 'Configure once game-wide. Pick a preset or customize any rule below.',
  },
);

const emit = defineEmits<{
  'update:modelValue': [value: RoomOptionsDto];
  'apply-preset': [options: RoomOptionsDto];
  save: [patch: UpdateRoomOptionsInputDto];
}>();

const REQUIRED_TARGET_OPTIONS: readonly SegmentedOption<RequiredTargets>[] = [
  { value: RequiredTargets.TitleAndArtist, label: 'Title & Artist' },
  { value: RequiredTargets.TitleOnly, label: 'Title Only' },
  { value: RequiredTargets.ArtistOnly, label: 'Artist Only' },
  { value: RequiredTargets.TitleOrArtist, label: 'Either' },
];

const SCORING_MODE_OPTIONS: readonly SegmentedOption<ScoringMode>[] = [
  { value: ScoringMode.Absolute, label: 'Absolute' },
  { value: ScoringMode.Relative, label: 'Relative' },
];

const TYPO_TOLERANCE_OPTIONS: readonly SegmentedOption<TypoTolerance>[] = [
  { value: TypoTolerance.Strict, label: 'Strict' },
  { value: TypoTolerance.Standard, label: 'Standard' },
  { value: TypoTolerance.Forgiving, label: 'Forgiving' },
];

const localOptions = ref<RoomOptionsDto>(cloneRoomOptions(props.modelValue));
const initialDetected = detectGameRulesPreset(props.modelValue);
const baselinePreset = ref<GameRulesPreset>(
  initialDetected === GameRulesPreset.Custom ? GameRulesPreset.Classic : initialDetected,
);
const advancedOpen = ref(false);

watch(
  () => props.modelValue,
  (next) => {
    localOptions.value = cloneRoomOptions(next);
    const detected = detectGameRulesPreset(next);
    if (detected !== GameRulesPreset.Custom) {
      baselinePreset.value = detected;
    }
  },
  { deep: true },
);

const activePreset = computed(() => detectGameRulesPreset(localOptions.value));
const activePresetLabel = computed(() => getGameRulesPresetLabel(activePreset.value));
const advancedTweaks = computed(() =>
  countAdvancedTweaksFromPreset(localOptions.value, baselinePreset.value),
);
const isDisabled = computed(() => props.locked || props.busy);
const wrongCooldownSeconds = computed(() =>
  Number((localOptions.value.matching.wrongGuessCooldownMs / 1000).toFixed(2)),
);
const showEndSongEarlyThreshold = computed(
  () =>
    localOptions.value.pacing.endSongEarlyMode !== EndSongEarlyMode.Off &&
    localOptions.value.pacing.endSongEarlyMode !== EndSongEarlyMode.AllSolved,
);

const dirtyChangeCount = computed(() => {
  const a = localOptions.value;
  const b = props.modelValue;
  const flags = [
    JSON.stringify(a.scoring) !== JSON.stringify(b.scoring),
    JSON.stringify(a.reveals) !== JSON.stringify(b.reveals),
    JSON.stringify(a.matching) !== JSON.stringify(b.matching),
    JSON.stringify(a.pacing) !== JSON.stringify(b.pacing),
    JSON.stringify(a.raffles) !== JSON.stringify(b.raffles),
    JSON.stringify(a.theme) !== JSON.stringify(b.theme),
  ];
  return flags.filter(Boolean).length;
});
const isDirty = computed(() => dirtyChangeCount.value > 0);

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
  baselinePreset.value = preset;
  const next = cloneRoomOptions(found.options);
  emitDraft(next);
  emit('apply-preset', cloneRoomOptions(next));
}

function resetAdvancedToPreset(): void {
  if (isDisabled.value) {
    return;
  }
  const found = GAME_RULES_PRESETS.find((p) => p.preset === baselinePreset.value) ?? GAME_RULES_PRESETS[0]!;
  const base = cloneRoomOptions(found.options);
  const current = localOptions.value;
  emitDraft({
    ...current,
    scoring: {
      ...base.scoring,
      scoringMode: current.scoring.scoringMode,
      relativeRoundTargetPoints: current.scoring.relativeRoundTargetPoints,
    },
    reveals: { ...base.reveals },
    matching: {
      ...base.matching,
      requiredTargets: current.matching.requiredTargets,
    },
    pacing: {
      ...base.pacing,
      songDurationSeconds: current.pacing.songDurationSeconds,
    },
  });
}

function discardChanges(): void {
  const reverted = cloneRoomOptions(props.modelValue);
  emitDraft(reverted);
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

function handleWrongCooldownInput(event: Event): void {
  const raw = Number((event.target as HTMLInputElement).value);
  const clampedSec = Number.isFinite(raw) ? Math.max(0, Math.min(10, raw)) : 0;
  updateMatching({ wrongGuessCooldownMs: Math.round(clampedSec * 1000) });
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
  advancedOpen,
  advancedTweaks,
  selectPreset,
  resetAdvancedToPreset,
  discardChanges,
  dirtyChangeCount,
  isDirty,
});
</script>

<template>
  <div class="flex flex-col gap-4 pb-6">
    <!-- Presets Header -->
    <section class="ms-card p-4" aria-labelledby="game-rules-presets-heading">
      <div class="flex justify-between items-center flex-wrap gap-2 mb-3">
        <div>
          <h2 id="game-rules-presets-heading" class="text-lg font-bold mb-1 inline-flex items-center gap-2">
            <SlidersVertical :size="18" class="text-accent shrink-0" aria-hidden="true" />
            <span>{{ heading }}</span>
          </h2>
          <p class="text-xs text-ink-muted mb-0">
            {{ subtitle }}
          </p>
        </div>
        <div class="flex items-center gap-2 flex-wrap">
          <span
            class="ms-badge px-2 py-1"
            :class="
              activePreset === GameRulesPreset.Custom
                ? 'ms-badge-accent'
                : 'bg-canvas border border-accent text-accent'
            "
            data-testid="active-preset-badge"
          >
            Preset: {{ activePresetLabel }}
          </span>
          <span
            v-if="locked"
            class="ms-badge ms-badge-muted px-2 py-1"
          >
            <Lock :size="11" aria-hidden="true" />
            <span>Locked once Round 1 begins</span>
          </span>
        </div>
      </div>

      <div class="grid grid-cols-1 md:grid-cols-2 gap-2" :class="{ 'opacity-75': locked }">
        <button
          v-for="def in GAME_RULES_PRESETS"
          :key="def.preset"
          type="button"
          class="ms-choice-card w-full h-full text-left"
          :class="{ 'ms-choice-card--active': activePreset === def.preset }"
          :aria-pressed="activePreset === def.preset"
          :disabled="isDisabled"
          :data-testid="`preset-card-${def.preset}`"
          @click="selectPreset(def.preset)"
        >
          <span class="flex justify-between items-center gap-2 mb-1">
            <span class="font-semibold">{{ def.label }}</span>
            <CheckCircle2 v-if="activePreset === def.preset" :size="16" class="text-accent shrink-0" aria-hidden="true" />
            <Circle v-else :size="16" class="text-ink-muted shrink-0" aria-hidden="true" />
          </span>
          <span class="text-xs text-ink-muted block">{{ def.description }}</span>
        </button>
      </div>
    </section>

    <!-- Core Rules (always visible) -->
    <section
      class="ms-card p-4 flex flex-col gap-3"
      :class="{ 'opacity-75': locked }"
      data-testid="core-rules-section"
      aria-labelledby="core-rules-heading"
    >
      <h3 id="core-rules-heading" class="text-sm font-bold mb-0 text-ink">Core Rules</h3>

      <div class="grid grid-cols-1 md:grid-cols-12 gap-3">
        <!-- Song Duration -->
        <div class="md:col-span-5">
          <div class="flex justify-between items-center flex-wrap gap-2 mb-1">
            <div class="inline-flex items-center">
              <label class="text-xs text-ink-muted mb-0" for="ruleSongDurationSeconds">
                Song Length (sec)
              </label>
              <InfoTooltip
                label="Song Length"
                text="Maximum guessing window per song (15–90 seconds). Shorter demo clips automatically cap at their audio length."
              />
            </div>
            <div class="flex items-center gap-1 flex-wrap" role="group" aria-label="Song duration presets">
              <button
                v-for="presetSec in SONG_DURATION_PRESET_SECONDS"
                :key="presetSec"
                type="button"
                class="ms-btn ms-btn-sm py-0.5 px-2 text-xs"
                :class="
                  localOptions.pacing.songDurationSeconds === presetSec
                    ? 'ms-btn-accent'
                    : 'ms-btn-ghost'
                "
                :aria-pressed="localOptions.pacing.songDurationSeconds === presetSec"
                :disabled="isDisabled"
                :data-testid="`song-duration-pill-${presetSec}`"
                @click="updatePacing({ songDurationSeconds: presetSec })"
              >
                {{ presetSec }}s
              </button>
            </div>
          </div>
          <input
            id="ruleSongDurationSeconds"
            type="number"
            class="ms-input ms-input-sm"
            :min="MIN_SONG_DURATION_SECONDS"
            :max="MAX_SONG_DURATION_SECONDS"
            step="5"
            :value="localOptions.pacing.songDurationSeconds"
            :disabled="isDisabled"
            data-testid="song-duration-input"
            @change="updatePacing({ songDurationSeconds: clampSongDurationSeconds(Number(($event.target as HTMLInputElement).value)) })"
          />
        </div>

        <!-- What to Guess -->
        <div class="md:col-span-4">
          <div class="inline-flex items-center mb-1">
            <span class="text-xs text-ink-muted">What to Guess</span>
            <InfoTooltip label="What to Guess" text="What players must guess: both Title and Artist, Title only, Artist only, or either one for full points. Single-target modes hide the other line until summary." />
          </div>
          <div>
            <SegmentedControl
              :model-value="localOptions.matching.requiredTargets"
              :options="REQUIRED_TARGET_OPTIONS"
              ariaLabel="Required Targets"
              id-prefix="ruleRequiredTargets"
              :disabled="isDisabled"
              @update:model-value="updateMatching({ requiredTargets: $event })"
            />
          </div>
        </div>

        <!-- Scoring Style -->
        <div class="md:col-span-3">
          <div class="inline-flex items-center mb-1">
            <span class="text-xs text-ink-muted">Scoring Style</span>
            <InfoTooltip label="Scoring Style" text="Absolute adds up all round points directly. Relative awards the round winner a fixed target score and scales everyone else proportionally." />
          </div>
          <div>
            <SegmentedControl
              :model-value="localOptions.scoring.scoringMode"
              :options="SCORING_MODE_OPTIONS"
              ariaLabel="Scoring Style"
              id-prefix="ruleScoringMode"
              :disabled="isDisabled"
              @update:model-value="updateScoring({ scoringMode: $event })"
            />
          </div>
        </div>

        <div v-if="localOptions.scoring.scoringMode === ScoringMode.Relative" class="md:col-span-4">
          <div class="inline-flex items-center mb-1">
            <label for="ruleRelativeRoundTarget" class="text-xs text-ink-muted">Round Winner Points</label>
            <InfoTooltip label="Round Winner Points" text="In Relative mode, whoever wins a round earns this many Game points (default 1,000). Everyone else earns a proportional share." />
          </div>
          <input
            id="ruleRelativeRoundTarget"
            type="number"
            class="ms-input ms-input-sm"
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

    <HostRaffleRulesSection
      :class="{ 'opacity-75': locked }"
      :model-value="localOptions.raffles"
      :disabled="isDisabled"
      @update:model-value="emitDraft({ ...localOptions, raffles: $event })"
    />

    <HostThemeRulesSection
      :class="{ 'opacity-75': locked }"
      :model-value="localOptions.theme ?? DEFAULT_THEME_RULES"
      :locked="locked"
      :disabled="busy"
      :raffles-enabled="localOptions.raffles?.enabled !== false"
      @update:model-value="emitDraft({ ...localOptions, theme: $event })"
    />

    <!-- Fine-Tune / Advanced Rules (collapsed by default) -->
    <section class="ms-card p-3.5 md:p-4 flex flex-col gap-3" :class="{ 'opacity-75': locked }">
      <div class="flex flex-wrap items-center justify-between gap-2">
        <button
          type="button"
          class="flex items-center gap-2 text-left text-sm font-bold text-ink cursor-pointer"
          :aria-expanded="advancedOpen"
          data-testid="advanced-rules-toggle"
          @click="advancedOpen = !advancedOpen"
        >
          <ChevronDown
            :size="16"
            class="text-ink-muted transition-transform shrink-0"
            :class="{ 'rotate-180': advancedOpen }"
            aria-hidden="true"
          />
          <span>Fine-Tune &amp; Advanced Rules</span>
          <span
            v-if="advancedTweaks.count > 0"
            class="ms-badge ms-badge-accent text-[0.7rem] ml-1"
            data-testid="advanced-tweaked-badge"
          >
            {{ advancedTweaks.count }} tweaked from {{ advancedTweaks.label }}
          </span>
        </button>

        <button
          v-if="advancedTweaks.count > 0 && !locked"
          type="button"
          class="ms-btn ms-btn-sm ms-btn-ghost inline-flex items-center gap-1.5"
          :disabled="isDisabled"
          data-testid="reset-to-preset-btn"
          @click="resetAdvancedToPreset"
        >
          <RotateCcw :size="13" aria-hidden="true" />
          <span>Reset to {{ advancedTweaks.label }}</span>
        </button>
      </div>

      <div v-if="advancedOpen" class="grid grid-cols-1 lg:grid-cols-2 gap-3 pt-1">
        <HostScoringRulesCard
          :scoring="localOptions.scoring"
          :song-duration-seconds="localOptions.pacing.songDurationSeconds"
          :disabled="isDisabled"
          @update="updateScoring"
        />

        <HostRevealRulesCard
          :reveals="localOptions.reveals"
          :song-duration-seconds="localOptions.pacing.songDurationSeconds"
          :disabled="isDisabled"
          @update="updateReveals"
        />

        <!-- Guessing & Matching -->
        <section class="ms-card p-3.5 md:p-4 h-full flex flex-col gap-3">
          <h3 class="text-sm font-bold mb-0 text-success inline-flex items-center gap-1.5">
            <CheckSquare :size="15" aria-hidden="true" />
            <span>Guessing &amp; Matching</span>
          </h3>

          <div class="grid grid-cols-1 sm:grid-cols-2 gap-2.5">
            <div class="sm:col-span-2">
              <div class="inline-flex items-center mb-1">
                <span class="text-xs text-ink-muted">Typo Tolerance</span>
                <InfoTooltip label="Typo Tolerance" text="How forgiving spelling checks are: Strict requires exact matches, Standard allows small typos, Forgiving allows extra typos." />
              </div>
              <div>
                <SegmentedControl
                  :model-value="localOptions.matching.typoTolerance"
                  :options="TYPO_TOLERANCE_OPTIONS"
                  ariaLabel="Typo Tolerance"
                  id-prefix="ruleTypoTolerance"
                  :disabled="isDisabled"
                  @update:model-value="updateMatching({ typoTolerance: $event })"
                />
              </div>
            </div>

            <div>
              <div class="inline-flex items-center mb-1">
                <label for="ruleWrongCooldownSec" class="text-xs text-ink-muted">Wrong Cooldown (sec)</label>
                <InfoTooltip label="Wrong Cooldown" text="Pause before a player can guess again after a wrong answer, in seconds. Set to 0 for no wait." />
              </div>
              <input
                id="ruleWrongCooldownSec"
                type="number"
                class="ms-input ms-input-sm"
                min="0"
                max="10"
                step="0.25"
                :value="wrongCooldownSeconds"
                :disabled="isDisabled"
                data-testid="wrong-cooldown-seconds-input"
                @input="handleWrongCooldownInput"
              />
            </div>

            <div>
              <div class="flex justify-between items-center flex-wrap mb-1 gap-1">
                <div class="inline-flex items-center whitespace-nowrap">
                  <label for="ruleMaxGuessesPerSong" class="text-xs text-ink-muted mb-0">Max Guesses / Song</label>
                  <InfoTooltip label="Max Guesses / Song" text="Limits total wrong/submitted attempts per song. Turn off Unlimited to cap guesses; locked-out players count as finished for early end." />
                </div>
                <label class="inline-flex items-center gap-1.5 text-xs text-ink-muted cursor-pointer shrink-0" for="ruleMaxGuessesUnlimited">
                  <input
                    id="ruleMaxGuessesUnlimited"
                    class="ms-checkbox"
                    type="checkbox"
                    :checked="localOptions.matching.maxGuessesPerSong === null"
                    :disabled="isDisabled"
                    @change="toggleMaxGuessesUnlimited"
                  />
                  <span>Unlimited</span>
                </label>
              </div>
              <input
                v-if="localOptions.matching.maxGuessesPerSong !== null"
                id="ruleMaxGuessesPerSong"
                type="number"
                class="ms-input ms-input-sm"
                min="1"
                max="50"
                :value="localOptions.matching.maxGuessesPerSong"
                :disabled="isDisabled"
                @input="updateMatching({ maxGuessesPerSong: Math.max(1, Math.min(50, Number(($event.target as HTMLInputElement).value) || 1)) })"
              />
              <div
                v-else
                class="ms-input ms-input-sm text-ink-muted opacity-75"
              >
                &infin; Unlimited guesses
              </div>
            </div>

            <div class="sm:col-span-2 flex flex-col gap-2 mt-1">
              <div class="inline-flex items-center gap-1">
                <label class="inline-flex items-center gap-2 text-xs cursor-pointer" for="ruleIgnoreLeadingThe">
                  <input
                    id="ruleIgnoreLeadingThe"
                    class="ms-switch"
                    type="checkbox"
                    switch
                    role="switch"
                    :checked="localOptions.matching.ignoreLeadingThe"
                    :disabled="isDisabled"
                    @change="updateMatching({ ignoreLeadingThe: ($event.target as HTMLInputElement).checked })"
                  />
                  <span>Ignore leading "The"</span>
                </label>
                <InfoTooltip label="Ignore leading The" text="Accepts answers with or without a starting 'The' (e.g. 'Beatles' matches 'The Beatles')." />
              </div>
              <div class="inline-flex items-center gap-1">
                <label class="inline-flex items-center gap-2 text-xs cursor-pointer" for="ruleAllowAmpersandSwap">
                  <input
                    id="ruleAllowAmpersandSwap"
                    class="ms-switch"
                    type="checkbox"
                    switch
                    role="switch"
                    :checked="localOptions.matching.allowAmpersandSwap"
                    :disabled="isDisabled"
                    @change="updateMatching({ allowAmpersandSwap: ($event.target as HTMLInputElement).checked })"
                  />
                  <span>Allow "&amp;" / "and" swap</span>
                </label>
                <InfoTooltip label="Allow & / and swap" text="Treats '&' and 'and' as interchangeable in guesses." />
              </div>
              <div class="inline-flex items-center gap-1">
                <label class="inline-flex items-center gap-2 text-xs cursor-pointer" for="ruleRequireFeaturedArtist">
                  <input
                    id="ruleRequireFeaturedArtist"
                    class="ms-switch"
                    type="checkbox"
                    switch
                    role="switch"
                    :checked="localOptions.matching.requireFeaturedArtist"
                    :disabled="isDisabled"
                    @change="updateMatching({ requireFeaturedArtist: ($event.target as HTMLInputElement).checked })"
                  />
                  <span>Require featured artists</span>
                </label>
                <InfoTooltip label="Require featured artists" text="When on, players must include featured or collaborating artists (e.g. 'Daft Punk feat. Pharrell'). When off, naming any individually credited artist counts." />
              </div>
              <div class="inline-flex items-center gap-1">
                <label class="inline-flex items-center gap-2 text-xs cursor-pointer" for="ruleStripEditionTags">
                  <input
                    id="ruleStripEditionTags"
                    class="ms-switch"
                    type="checkbox"
                    switch
                    role="switch"
                    :checked="localOptions.matching.stripEditionTags"
                    :disabled="isDisabled"
                    @change="updateMatching({ stripEditionTags: ($event.target as HTMLInputElement).checked })"
                  />
                  <span>Strip edition tags (Remastered, Live, etc.)</span>
                </label>
                <InfoTooltip label="Strip edition tags" text="Removes trailing tags like '(Remastered)' or '- Radio Edit' so players don't have to type them." />
              </div>
            </div>
          </div>
        </section>

        <!-- Pacing & Visibility -->
        <section class="ms-card p-3.5 md:p-4 h-full flex flex-col gap-3">
          <h3 class="text-sm font-bold mb-0 text-ink inline-flex items-center gap-1.5">
            <Gauge :size="15" aria-hidden="true" />
            <span>Pacing &amp; Visibility</span>
          </h3>

          <div class="grid grid-cols-12 gap-2.5">
            <div :class="showEndSongEarlyThreshold ? 'col-span-7' : 'col-span-12'">
              <div class="inline-flex items-center mb-1">
                <label for="ruleEndSongEarlyMode" class="text-xs text-ink-muted">End Song Early</label>
                <InfoTooltip label="End Song Early" text="Ends the song before playback finishes once enough players are done (solved, passed, or out of guesses)." />
              </div>
              <select
                id="ruleEndSongEarlyMode"
                class="ms-select ms-select-sm"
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

            <div v-if="showEndSongEarlyThreshold" class="col-span-5">
              <div class="inline-flex items-center mb-1">
                <label for="ruleEndSongEarlyThreshold" class="text-xs text-ink-muted">Threshold</label>
                <InfoTooltip label="Threshold" text="Percent of players (for % mode) or number of solvers (for First N mode) needed to end the song early." />
              </div>
              <input
                id="ruleEndSongEarlyThreshold"
                type="number"
                class="ms-input ms-input-sm"
                min="1"
                max="100"
                :value="localOptions.pacing.endSongEarlyThreshold"
                :disabled="isDisabled"
                @input="updatePacing({ endSongEarlyThreshold: Number(($event.target as HTMLInputElement).value) })"
              />
            </div>

            <div class="col-span-12 flex flex-col gap-2 mt-1">
              <div class="inline-flex items-center gap-1">
                <label class="inline-flex items-center gap-2 text-xs cursor-pointer" for="ruleAllowPlayerPass">
                  <input
                    id="ruleAllowPlayerPass"
                    class="ms-switch"
                    type="checkbox"
                    switch
                    role="switch"
                    :checked="localOptions.pacing.allowPlayerPass"
                    :disabled="isDisabled"
                    @change="updatePacing({ allowPlayerPass: ($event.target as HTMLInputElement).checked })"
                  />
                  <span>Allow Give Up button</span>
                </label>
                <InfoTooltip label="Allow Give Up" text="Shows a Give Up button on player phones so stuck players can forfeit the rest of the song while keeping any partial points." />
              </div>
              <div class="inline-flex items-center gap-1">
                <label class="inline-flex items-center gap-2 text-xs cursor-pointer" for="ruleLockRoomAfterStart">
                  <input
                    id="ruleLockRoomAfterStart"
                    class="ms-switch"
                    type="checkbox"
                    switch
                    role="switch"
                    :checked="localOptions.pacing.lockRoomAfterStart"
                    :disabled="isDisabled"
                    @change="updatePacing({ lockRoomAfterStart: ($event.target as HTMLInputElement).checked })"
                  />
                  <span>Lock room to new players after start</span>
                </label>
                <InfoTooltip label="Lock room after start" text="Blocks new players from joining once Round 1 begins. Already-joined players can still reconnect." />
              </div>
              <div class="inline-flex items-center gap-1">
                <label class="inline-flex items-center gap-2 text-xs cursor-pointer" for="ruleHideLiveScores">
                  <input
                    id="ruleHideLiveScores"
                    class="ms-switch"
                    type="checkbox"
                    switch
                    role="switch"
                    :checked="localOptions.pacing.hideLiveScoresUntilSummary"
                    :disabled="isDisabled"
                    @change="updatePacing({ hideLiveScoresUntilSummary: ($event.target as HTMLInputElement).checked })"
                  />
                  <span>Hide standings until Round Summary</span>
                </label>
                <InfoTooltip label="Hide standings until Round Summary" text="Keeps room standings hidden after each individual song and reveals them only at Round Summary and Final Standings." />
              </div>
              <div class="inline-flex items-center gap-1">
                <label class="inline-flex items-center gap-2 text-xs cursor-pointer" for="ruleShowStageSolvers">
                  <input
                    id="ruleShowStageSolvers"
                    class="ms-switch"
                    type="checkbox"
                    switch
                    role="switch"
                    :checked="localOptions.pacing.showStageSolvers"
                    :disabled="isDisabled"
                    @change="updatePacing({ showStageSolvers: ($event.target as HTMLInputElement).checked })"
                  />
                  <span>Show solver names/counts on Stage</span>
                </label>
                <InfoTooltip label="Show solver names/counts on Stage" text="Shows who has solved and solver counts on the big-screen Stage Display during active play." />
              </div>
            </div>
          </div>
        </section>
      </div>
    </section>

    <UnsavedChangesBar
      :change-count="showSaveButton && !locked ? dirtyChangeCount : 0"
      :busy="busy"
      aria-label="Unsaved game rules changes"
      @discard="discardChanges"
      @save="handleSave"
    />
  </div>
</template>
