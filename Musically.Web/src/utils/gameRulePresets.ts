import {
  DEFAULT_THEME_RULES,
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
    raffles: options.raffles
      ? {
          enabled: options.raffles.enabled,
          rules: (options.raffles.rules ?? DEFAULT_RAFFLE_RULES).map((r) => ({ ...r })),
        }
      : createDefaultRaffleOptions(true),
    theme: options.theme ? { ...options.theme } : { ...DEFAULT_THEME_RULES },
  };
}

export interface RaffleRuleDescriptor {
  ruleKey: string;
  label: string;
  tooltip: string;
  icon: string;
  iconClass: string;
  hasDigitPattern: boolean;
  allowMultiple: boolean;
  defaultTicketsAwarded: number;
  defaultPattern: string | null;
}

/**
 * Registry of drink raffle rule types driving the Game Rules builder and "+ Add Rule" menu.
 * Add a new descriptor here when registering a matching backend IRaffleTicketRule.
 */
export const RAFFLE_RULE_DESCRIPTORS: readonly RaffleRuleDescriptor[] = [
  {
    ruleKey: 'song_participation',
    label: 'Song Participation',
    tooltip:
      'Awards tickets once per song when a player submits at least one real guess. Passing without guessing awards 0.',
    icon: 'bi-check2-circle',
    iconClass: 'text-success',
    hasDigitPattern: false,
    allowMultiple: false,
    defaultTicketsAwarded: 1,
    defaultPattern: null,
  },
  {
    ruleKey: 'song_winner',
    label: 'Song Winner',
    tooltip:
      'Awards tickets to the highest-scoring player(s) on the song (ties included; once per winning team in Teams Mode).',
    icon: 'bi-trophy',
    iconClass: 'text-warning',
    hasDigitPattern: false,
    allowMultiple: false,
    defaultTicketsAwarded: 1,
    defaultPattern: null,
  },
  {
    ruleKey: 'song_score_suffix',
    label: 'Score Ends In',
    tooltip:
      'Awards tickets when a player’s song score ends in these digits. Longest matching suffix wins precedence (e.g., 111 replaces 11).',
    icon: 'bi-hash',
    iconClass: 'text-warning',
    hasDigitPattern: true,
    allowMultiple: true,
    defaultTicketsAwarded: 2,
    defaultPattern: '77',
  },
  {
    ruleKey: 'song_score_contains',
    label: 'Score Includes',
    tooltip:
      'Awards tickets when these digits appear anywhere in the player’s song score (e.g., 11 matches 1120 or 411). Longest match wins precedence.',
    icon: 'bi-search',
    iconClass: 'text-info',
    hasDigitPattern: true,
    allowMultiple: true,
    defaultTicketsAwarded: 1,
    defaultPattern: '11',
  },
];

export function getRaffleRuleDescriptor(ruleKey: string): RaffleRuleDescriptor | undefined {
  return RAFFLE_RULE_DESCRIPTORS.find((d) => d.ruleKey === ruleKey);
}

export const DEFAULT_RAFFLE_RULES = [
  { ruleKey: 'song_participation', enabled: true, ticketsAwarded: 1, suffix: null, priority: 10 },
  { ruleKey: 'song_winner', enabled: true, ticketsAwarded: 1, suffix: null, priority: 20 },
  { ruleKey: 'song_score_contains', enabled: true, ticketsAwarded: 1, suffix: '11', priority: 30 },
  { ruleKey: 'song_score_suffix', enabled: true, ticketsAwarded: 11, suffix: '111', priority: 40 },
];

export function createDefaultRaffleOptions(enabled = true) {
  return {
    enabled,
    rules: DEFAULT_RAFFLE_RULES.map((r) => ({ ...r })),
  };
}

export const DEFAULT_SONG_DURATION_SECONDS = 60;
export const MIN_SONG_DURATION_SECONDS = 15;
export const MAX_SONG_DURATION_SECONDS = 90;
export const SONG_DURATION_PRESET_SECONDS = [20, 30, 45, 60] as const;

export function clampSongDurationSeconds(seconds: number): number {
  if (!Number.isFinite(seconds)) {
    return DEFAULT_SONG_DURATION_SECONDS;
  }
  return Math.min(
    MAX_SONG_DURATION_SECONDS,
    Math.max(MIN_SONG_DURATION_SECONDS, Math.round(seconds)),
  );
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
    songDurationSeconds: DEFAULT_SONG_DURATION_SECONDS,
  },
  autoAdvanceEnabled: false,
  summaryDurationMs: DEFAULT_SUMMARY_DURATION_MS,
  scoreboardRevealIntervalMs: DEFAULT_REVEAL_INTERVAL_MS,
  raffles: createDefaultRaffleOptions(true),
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
      'Forgiving spelling, helpful common-first letters, zero cooldown, and a Give Up button.',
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
      raffles: createDefaultRaffleOptions(false),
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
        songDurationSeconds: 30,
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
