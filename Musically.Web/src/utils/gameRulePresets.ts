import {
  DecayCurve,
  EndSongEarlyMode,
  GameRulesPreset,
  RequiredTargets,
  RevealOrder,
  RevealTargetMode,
  type RoomOptionsDto,
  ScoringMode,
  ShowWordStructure,
  TypoTolerance,
} from '@/types/game';
import { DEFAULT_SUMMARY_DURATION_MS } from '@/utils/maskUtils';
import { DEFAULT_REVEAL_INTERVAL_MS } from '@/utils/scoreboardReveal';

export interface GameRulesPresetDefinition {
  preset: GameRulesPreset;
  label: string;
  description: string;
  options: RoomOptionsDto;
}

export interface DecayCurveOption {
  value: DecayCurve;
  label: string;
  description: string;
}

export const DECAY_CURVE_OPTIONS: readonly DecayCurveOption[] = [
  {
    value: DecayCurve.Linear,
    label: 'Steady (Linear)',
    description: 'Points drop at a steady, even pace from start to finish.',
  },
  {
    value: DecayCurve.Flat,
    label: 'Flat',
    description: 'Same points no matter when you answer during the song.',
  },
  {
    value: DecayCurve.Stepped,
    label: 'Stepped',
    description: 'Points drop in 4 clear steps every quarter of the song.',
  },
  {
    value: DecayCurve.Exponential,
    label: 'Fast Drop (Exponential)',
    description: 'Points drop faster early, rewarding quick guesses.',
  },
];

export function getDecayCurveDescription(curve: DecayCurve): string {
  return (
    DECAY_CURVE_OPTIONS.find((opt) => opt.value === curve)?.description ??
    DECAY_CURVE_OPTIONS[0]!.description
  );
}

export function cloneRoomOptions(options: RoomOptionsDto): RoomOptionsDto {
  return {
    scoring: { ...options.scoring },
    reveals: { ...options.reveals },
    matching: { ...options.matching },
    pacing: { ...options.pacing },
    autoAdvanceEnabled: options.autoAdvanceEnabled,
    summaryDurationMs: options.summaryDurationMs,
    scoreboardRevealIntervalMs: options.scoreboardRevealIntervalMs,
  };
}

export const CLASSIC_ROOM_OPTIONS: RoomOptionsDto = {
  scoring: {
    scoringMode: ScoringMode.Absolute,
    maxSongPoints: 1000,
    minFloorPoints: 150,
    titlePointSharePercent: 50,
    decayCurve: DecayCurve.Linear,
    wrongGuessPenalty: 0,
    relativeRoundTargetPoints: 1000,
  },
  reveals: {
    maxRevealPercent: 100,
    initialSilenceSeconds: 8,
    finalRevealBufferSeconds: 4,
    revealOrder: RevealOrder.RareFirst,
    revealTargetMode: RevealTargetMode.SharedBag,
    showWordStructure: ShowWordStructure.SpacesAndPunctuation,
  },
  matching: {
    requiredTargets: RequiredTargets.TitleAndArtist,
    wrongGuessCooldownMs: 1000,
    maxGuessesPerSong: null,
    typoTolerance: TypoTolerance.Standard,
    ignoreLeadingThe: true,
    allowAmpersandSwap: true,
    requireFeaturedArtist: false,
    stripEditionTags: true,
  },
  pacing: {
    allowPlayerPass: false,
    endSongEarlyMode: EndSongEarlyMode.AllSolved,
    endSongEarlyThreshold: 100,
    lockRoomAfterStart: false,
    hideLiveScoresUntilSummary: false,
    showStageSolvers: true,
  },
  autoAdvanceEnabled: false,
  summaryDurationMs: DEFAULT_SUMMARY_DURATION_MS,
  scoreboardRevealIntervalMs: DEFAULT_REVEAL_INTERVAL_MS,
};

export function createDefaultRoomOptions(): RoomOptionsDto {
  return cloneRoomOptions(CLASSIC_ROOM_OPTIONS);
}

export const GAME_RULES_PRESETS: readonly GameRulesPresetDefinition[] = [
  {
    preset: GameRulesPreset.Classic,
    label: 'Classic',
    description:
      'Balanced trivia with steady point decay, rare-letters-first hints, and standard typo forgiveness.',
    options: CLASSIC_ROOM_OPTIONS,
  },
  {
    preset: GameRulesPreset.PartyCasual,
    label: 'Party / Casual',
    description:
      'Forgiving spelling, helpful common-first letters, zero cooldown, and a Give Up / Pass button.',
    options: {
      ...cloneRoomOptions(CLASSIC_ROOM_OPTIONS),
      scoring: {
        ...CLASSIC_ROOM_OPTIONS.scoring,
        minFloorPoints: 200,
      },
      reveals: {
        ...CLASSIC_ROOM_OPTIONS.reveals,
        initialSilenceSeconds: 4,
        revealOrder: RevealOrder.CommonFirst,
      },
      matching: {
        ...CLASSIC_ROOM_OPTIONS.matching,
        wrongGuessCooldownMs: 0,
        typoTolerance: TypoTolerance.Forgiving,
      },
      pacing: {
        ...CLASSIC_ROOM_OPTIONS.pacing,
        allowPlayerPass: true,
      },
    },
  },
  {
    preset: GameRulesPreset.HardcorePurist,
    label: 'Hardcore Purist',
    description:
      'Audio-only with no letter hints, exact spelling, fast early point drop, and wrong-guess penalties.',
    options: {
      ...cloneRoomOptions(CLASSIC_ROOM_OPTIONS),
      scoring: {
        ...CLASSIC_ROOM_OPTIONS.scoring,
        minFloorPoints: 0,
        decayCurve: DecayCurve.Exponential,
        wrongGuessPenalty: 50,
      },
      reveals: {
        ...CLASSIC_ROOM_OPTIONS.reveals,
        maxRevealPercent: 0,
        initialSilenceSeconds: 0,
      },
      matching: {
        ...CLASSIC_ROOM_OPTIONS.matching,
        wrongGuessCooldownMs: 1500,
        typoTolerance: TypoTolerance.Strict,
      },
    },
  },
  {
    preset: GameRulesPreset.SpeedBlitz,
    label: 'Speed Blitz',
    description:
      'Fast-paced rounds with quick word-start hints, early cutoff after 3 solvers, and auto-advance.',
    options: {
      ...cloneRoomOptions(CLASSIC_ROOM_OPTIONS),
      scoring: {
        ...CLASSIC_ROOM_OPTIONS.scoring,
        decayCurve: DecayCurve.Exponential,
      },
      reveals: {
        ...CLASSIC_ROOM_OPTIONS.reveals,
        initialSilenceSeconds: 2,
        revealOrder: RevealOrder.WordStartsFirst,
      },
      matching: {
        ...CLASSIC_ROOM_OPTIONS.matching,
        wrongGuessCooldownMs: 500,
      },
      pacing: {
        ...CLASSIC_ROOM_OPTIONS.pacing,
        allowPlayerPass: true,
        endSongEarlyMode: EndSongEarlyMode.FirstNSolvers,
        endSongEarlyThreshold: 3,
      },
      autoAdvanceEnabled: true,
      summaryDurationMs: 5000,
    },
  },
];

function shallowEqual(a: object, b: object): boolean {
  const keysA = Object.keys(a) as (keyof typeof a)[];
  const keysB = Object.keys(b) as (keyof typeof b)[];
  if (keysA.length !== keysB.length) {
    return false;
  }
  return keysA.every((key) => a[key] === b[key]);
}

export function detectGameRulesPreset(options: RoomOptionsDto): GameRulesPreset {
  for (const def of GAME_RULES_PRESETS) {
    if (
      shallowEqual(options.scoring, def.options.scoring) &&
      shallowEqual(options.reveals, def.options.reveals) &&
      shallowEqual(options.matching, def.options.matching) &&
      shallowEqual(options.pacing, def.options.pacing)
    ) {
      return def.preset;
    }
  }
  return GameRulesPreset.Custom;
}

export function getGameRulesPresetLabel(preset: GameRulesPreset): string {
  return GAME_RULES_PRESETS.find((def) => def.preset === preset)?.label ?? 'Custom';
}
