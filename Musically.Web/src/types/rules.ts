export enum ScoringMode {
  Absolute = 0,
  Relative = 1,
}

export enum DecayCurve {
  Linear = 0,
  Flat = 1,
  Stepped = 2,
  Exponential = 3,
}

export enum RevealOrder {
  RareFirst = 0,
  CommonFirst = 1,
  Random = 2,
  WordStartsFirst = 3,
  LeftToRight = 4,
}

export enum RevealTargetMode {
  SharedBag = 0,
  SeparateBalancedPools = 1,
  TitleOnly = 2,
  ArtistOnly = 3,
}

export enum ShowWordStructure {
  SpacesAndPunctuation = 0,
  WordLengthsOnly = 1,
  HiddenBoundaries = 2,
}

export enum RequiredTargets {
  TitleAndArtist = 0,
  TitleOnly = 1,
  ArtistOnly = 2,
  TitleOrArtist = 3,
}

export enum TypoTolerance {
  Strict = 0,
  Standard = 1,
  Forgiving = 2,
}

export enum EndSongEarlyMode {
  Off = 0,
  AllSolved = 1,
  PercentSolved = 2,
  FirstNSolvers = 3,
}

export enum GameRulesPreset {
  Custom = 0,
  Classic = 1,
  PartyCasual = 2,
  HardcorePurist = 3,
  SpeedBlitz = 4,
}

export interface ScoringRulesDto {
  scoringMode: ScoringMode;
  maxSongPoints: number;
  minFloorPoints: number;
  titlePointSharePercent: number;
  decayCurve: DecayCurve;
  wrongGuessPenalty: number;
  relativeRoundTargetPoints: number;
}

export interface RevealRulesDto {
  maxRevealPercent: number;
  initialSilenceSeconds: number;
  finalRevealBufferSeconds: number;
  revealOrder: RevealOrder;
  revealTargetMode: RevealTargetMode;
  showWordStructure: ShowWordStructure;
}

export interface MatchingRulesDto {
  requiredTargets: RequiredTargets;
  wrongGuessCooldownMs: number;
  maxGuessesPerSong: number | null;
  typoTolerance: TypoTolerance;
  ignoreLeadingThe: boolean;
  allowAmpersandSwap: boolean;
  requireFeaturedArtist: boolean;
  stripEditionTags: boolean;
}

export interface PacingRulesDto {
  allowPlayerPass: boolean;
  endSongEarlyMode: EndSongEarlyMode;
  endSongEarlyThreshold: number;
  lockRoomAfterStart: boolean;
  hideLiveScoresUntilSummary: boolean;
  showStageSolvers: boolean;
  songDurationSeconds: number;
}

