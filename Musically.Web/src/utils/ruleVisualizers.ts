import {
  DecayCurve,
  GameRulesPreset,
  RevealOrder,
  type RevealRulesDto,
  RevealTargetMode,
  type RoomOptionsDto,
  type ScoringRulesDto,
  ShowWordStructure,
} from '@/types/game';
import { CLASSIC_ROOM_OPTIONS, GAME_RULES_PRESETS } from '@/utils/gameRulePresets';

const ENGLISH_LETTER_FREQ: Readonly<Record<string, number>> = {
  E: 12.7, T: 9.1, A: 8.2, O: 7.5, I: 7.0, N: 6.7, S: 6.3, H: 6.1, R: 6.0,
  D: 4.3, L: 4.0, C: 2.8, U: 2.8, M: 2.4, W: 2.4, F: 2.2, G: 2.0, Y: 2.0,
  P: 1.9, B: 1.5, V: 1.0, K: 0.8, J: 0.15, X: 0.15, Q: 0.1, Z: 0.07,
};

function isRevealableChar(ch: string): boolean {
  return /[a-zA-Z0-9]/.test(ch);
}

function deterministicHash(seed: string): number {
  let hash = 2166136261;
  for (let i = 0; i < seed.length; i += 1) {
    hash ^= seed.charCodeAt(i);
    hash = Math.imul(hash, 16777619);
  }
  return hash >>> 0;
}

/**
 * Pure decay calculation mirroring `Musically.API/Game/Rules/ScoreCalculator.cs`.
 */
export function calculateDecayPoints(
  elapsedSeconds: number,
  durationSeconds: number,
  scoring: Pick<ScoringRulesDto, 'decayCurve' | 'maxSongPoints' | 'minFloorPoints'>,
): number {
  const maxPoints = Math.max(0, Math.round(scoring.maxSongPoints));
  const minPoints = Math.min(maxPoints, Math.max(0, Math.round(scoring.minFloorPoints)));
  const safeDuration = Math.max(1, durationSeconds);
  const t = Math.min(1, Math.max(0, elapsedSeconds / safeDuration));

  let remainingFraction: number;
  switch (scoring.decayCurve) {
    case DecayCurve.Flat:
      remainingFraction = 1.0;
      break;
    case DecayCurve.Stepped:
      if (t < 0.25) remainingFraction = 1.0;
      else if (t < 0.5) remainingFraction = 0.67;
      else if (t < 0.75) remainingFraction = 0.33;
      else remainingFraction = 0.0;
      break;
    case DecayCurve.Exponential:
      remainingFraction = Math.pow(1.0 - t, 2);
      break;
    case DecayCurve.Linear:
    default:
      remainingFraction = 1.0 - t;
      break;
  }

  return Math.round(minPoints + (maxPoints - minPoints) * remainingFraction);
}

export interface DecaySparklineData {
  polyline: string;
  areaPath: string;
  startPoints: number;
  midPoints: number;
  endPoints: number;
  maxPoints: number;
  minPoints: number;
}

export function buildDecaySparkline(
  scoring: Pick<ScoringRulesDto, 'decayCurve' | 'maxSongPoints' | 'minFloorPoints'>,
  durationSeconds: number,
  width = 260,
  height = 64,
  padding = 6,
): DecaySparklineData {
  const safeDuration = Math.max(1, durationSeconds);
  const maxPoints = Math.max(0, Math.round(scoring.maxSongPoints));
  const minPoints = Math.min(maxPoints, Math.max(0, Math.round(scoring.minFloorPoints)));
  const innerW = Math.max(1, width - padding * 2);
  const innerH = Math.max(1, height - padding * 2);
  const range = Math.max(1, maxPoints);

  const toX = (t: number) => padding + t * innerW;
  const toY = (pts: number) => padding + (1 - Math.min(1, Math.max(0, pts / range))) * innerH;

  const sampleCount = 40;
  const coords: { x: number; y: number }[] = [];

  if (scoring.decayCurve === DecayCurve.Stepped) {
    const steps: readonly [number, number][] = [
      [0, calculateDecayPoints(0, safeDuration, scoring)],
      [0.25, calculateDecayPoints(0, safeDuration, scoring)],
      [0.25, calculateDecayPoints(safeDuration * 0.3, safeDuration, scoring)],
      [0.5, calculateDecayPoints(safeDuration * 0.3, safeDuration, scoring)],
      [0.5, calculateDecayPoints(safeDuration * 0.6, safeDuration, scoring)],
      [0.75, calculateDecayPoints(safeDuration * 0.6, safeDuration, scoring)],
      [0.75, calculateDecayPoints(safeDuration * 0.9, safeDuration, scoring)],
      [1, calculateDecayPoints(safeDuration, safeDuration, scoring)],
    ];
    for (const [t, pts] of steps) {
      coords.push({ x: toX(t), y: toY(pts) });
    }
  } else {
    for (let i = 0; i <= sampleCount; i += 1) {
      const t = i / sampleCount;
      const pts = calculateDecayPoints(t * safeDuration, safeDuration, scoring);
      coords.push({ x: toX(t), y: toY(pts) });
    }
  }

  const polyline = coords.map((p) => `${p.x.toFixed(1)},${p.y.toFixed(1)}`).join(' ');
  const bottomY = (height - padding).toFixed(1);
  const first = coords[0]!;
  const last = coords[coords.length - 1]!;
  const areaPath =
    `M ${first.x.toFixed(1)} ${bottomY} ` +
    coords.map((p) => `L ${p.x.toFixed(1)} ${p.y.toFixed(1)}`).join(' ') +
    ` L ${last.x.toFixed(1)} ${bottomY} Z`;

  return {
    polyline,
    areaPath,
    startPoints: calculateDecayPoints(0, safeDuration, scoring),
    midPoints: calculateDecayPoints(safeDuration / 2, safeDuration, scoring),
    endPoints: calculateDecayPoints(safeDuration, safeDuration, scoring),
    maxPoints,
    minPoints,
  };
}

interface IndexedChar {
  target: 'title' | 'artist';
  index: number;
  char: string;
  isWordStart: boolean;
  freq: number;
  randomKey: number;
}

function collectRevealableChars(text: string, target: 'title' | 'artist'): IndexedChar[] {
  const items: IndexedChar[] = [];
  for (let i = 0; i < text.length; i += 1) {
    const ch = text[i]!;
    if (!isRevealableChar(ch)) {
      continue;
    }
    const prev = i > 0 ? text[i - 1]! : ' ';
    const upper = ch.toUpperCase();
    items.push({
      target,
      index: i,
      char: ch,
      isWordStart: i === 0 || prev === ' ',
      freq: ENGLISH_LETTER_FREQ[upper] ?? 5.0,
      randomKey: deterministicHash(`${target}:${i}:${upper}`),
    });
  }
  return items;
}

function sortByRevealOrder(items: IndexedChar[], order: RevealOrder): IndexedChar[] {
  const copy = [...items];
  switch (order) {
    case RevealOrder.RareFirst:
      return copy.sort((a, b) => a.freq - b.freq || a.index - b.index);
    case RevealOrder.CommonFirst:
      return copy.sort((a, b) => b.freq - a.freq || a.index - b.index);
    case RevealOrder.Random:
      return copy.sort((a, b) => a.randomKey - b.randomKey || a.index - b.index);
    case RevealOrder.WordStartsFirst:
      return copy.sort(
        (a, b) =>
          Number(b.isWordStart) - Number(a.isWordStart) ||
          a.index - b.index ||
          a.target.localeCompare(b.target),
      );
    case RevealOrder.LeftToRight:
    default:
      return copy.sort((a, b) => a.index - b.index || a.target.localeCompare(b.target));
  }
}

function formatMaskedLine(
  text: string,
  revealedSet: ReadonlySet<number>,
  structure: ShowWordStructure,
): string {
  const out: string[] = [];
  for (let i = 0; i < text.length; i += 1) {
    const ch = text[i]!;
    if (isRevealableChar(ch)) {
      out.push(revealedSet.has(i) ? ch : '_');
    } else if (structure === ShowWordStructure.HiddenBoundaries) {
      // Omit word spaces and punctuation entirely to hide word breaks.
    } else if (structure === ShowWordStructure.WordLengthsOnly) {
      if (ch === ' ') {
        out.push(' ');
      }
    } else {
      out.push(ch);
    }
  }
  return out.join('');
}

export interface SampleRevealResult {
  titleMask: string;
  artistMask: string;
  revealedCount: number;
  totalCount: number;
}

/**
 * Deterministic sample-track preview mirroring reveal timing, ordering, target mode, and word structure.
 */
export function simulateSampleReveal(
  reveals: RevealRulesDto,
  durationSeconds: number,
  elapsedSeconds: number,
  sampleTitle = "Don't Stop Me Now",
  sampleArtist = 'Queen',
): SampleRevealResult {
  const titleChars = collectRevealableChars(sampleTitle, 'title');
  const artistChars = collectRevealableChars(sampleArtist, 'artist');

  const safeDuration = Math.max(1, durationSeconds);
  const clampedElapsed = Math.min(safeDuration, Math.max(0, elapsedSeconds));
  const activeStart = Math.max(0, reveals.initialSilenceSeconds);
  const activeEnd = Math.max(activeStart, safeDuration - Math.max(0, reveals.finalRevealBufferSeconds));
  const maxPct = Math.min(100, Math.max(0, reveals.maxRevealPercent)) / 100;

  let progress = 0;
  if (maxPct > 0 && clampedElapsed >= activeStart) {
    if (activeEnd <= activeStart || clampedElapsed >= activeEnd) {
      progress = 1;
    } else {
      progress = (clampedElapsed - activeStart) / (activeEnd - activeStart);
    }
  }

  const revealedTitle = new Set<number>();
  const revealedArtist = new Set<number>();

  let totalCount = titleChars.length + artistChars.length;
  if (reveals.revealTargetMode === RevealTargetMode.TitleOnly) {
    totalCount = titleChars.length;
    const ordered = sortByRevealOrder(titleChars, reveals.revealOrder);
    const take = Math.floor(ordered.length * maxPct * progress);
    for (const item of ordered.slice(0, take)) {
      revealedTitle.add(item.index);
    }
  } else if (reveals.revealTargetMode === RevealTargetMode.ArtistOnly) {
    totalCount = artistChars.length;
    const ordered = sortByRevealOrder(artistChars, reveals.revealOrder);
    const take = Math.floor(ordered.length * maxPct * progress);
    for (const item of ordered.slice(0, take)) {
      revealedArtist.add(item.index);
    }
  } else if (reveals.revealTargetMode === RevealTargetMode.SeparateBalancedPools) {
    const orderedTitle = sortByRevealOrder(titleChars, reveals.revealOrder);
    const orderedArtist = sortByRevealOrder(artistChars, reveals.revealOrder);
    const takeTitle = Math.floor(orderedTitle.length * maxPct * progress);
    const takeArtist = Math.floor(orderedArtist.length * maxPct * progress);
    for (const item of orderedTitle.slice(0, takeTitle)) {
      revealedTitle.add(item.index);
    }
    for (const item of orderedArtist.slice(0, takeArtist)) {
      revealedArtist.add(item.index);
    }
  } else {
    // SharedBag: interleave ordered Title & Artist pools deterministically.
    const orderedTitle = sortByRevealOrder(titleChars, reveals.revealOrder);
    const orderedArtist = sortByRevealOrder(artistChars, reveals.revealOrder);
    const combined: IndexedChar[] = [];
    const maxLen = Math.max(orderedTitle.length, orderedArtist.length);
    for (let i = 0; i < maxLen; i += 1) {
      if (i < orderedTitle.length) combined.push(orderedTitle[i]!);
      if (i < orderedArtist.length) combined.push(orderedArtist[i]!);
    }
    const take = Math.floor(combined.length * maxPct * progress);
    for (const item of combined.slice(0, take)) {
      if (item.target === 'title') revealedTitle.add(item.index);
      else revealedArtist.add(item.index);
    }
  }

  return {
    titleMask: formatMaskedLine(sampleTitle, revealedTitle, reveals.showWordStructure),
    artistMask: formatMaskedLine(sampleArtist, revealedArtist, reveals.showWordStructure),
    revealedCount: revealedTitle.size + revealedArtist.size,
    totalCount,
  };
}

export interface AdvancedTweaksSummary {
  preset: GameRulesPreset;
  label: string;
  count: number;
}

/**
 * Counts how many Advanced/Fine-Tune fields diverge from the given baseline preset.
 * Excludes Core fields (`songDurationSeconds`, `requiredTargets`, `scoringMode`, `relativeRoundTargetPoints`, raffles, theme).
 */
export function countAdvancedTweaksFromPreset(
  options: RoomOptionsDto,
  basePreset: GameRulesPreset,
): AdvancedTweaksSummary {
  const def =
    GAME_RULES_PRESETS.find((p) => p.preset === basePreset) ??
    GAME_RULES_PRESETS.find((p) => p.preset === GameRulesPreset.Classic)!;
  const baseline = def.options ?? CLASSIC_ROOM_OPTIONS;

  let count = 0;
  // Advanced scoring fields
  if (options.scoring.decayCurve !== baseline.scoring.decayCurve) count += 1;
  if (options.scoring.maxSongPoints !== baseline.scoring.maxSongPoints) count += 1;
  if (options.scoring.minFloorPoints !== baseline.scoring.minFloorPoints) count += 1;
  if (options.scoring.titlePointSharePercent !== baseline.scoring.titlePointSharePercent) count += 1;
  if (options.scoring.wrongGuessPenalty !== baseline.scoring.wrongGuessPenalty) count += 1;

  // Reveal fields
  if (options.reveals.maxRevealPercent !== baseline.reveals.maxRevealPercent) count += 1;
  if (options.reveals.initialSilenceSeconds !== baseline.reveals.initialSilenceSeconds) count += 1;
  if (options.reveals.finalRevealBufferSeconds !== baseline.reveals.finalRevealBufferSeconds) count += 1;
  if (options.reveals.revealOrder !== baseline.reveals.revealOrder) count += 1;
  if (options.reveals.revealTargetMode !== baseline.reveals.revealTargetMode) count += 1;
  if (options.reveals.showWordStructure !== baseline.reveals.showWordStructure) count += 1;

  // Advanced matching fields
  if (options.matching.typoTolerance !== baseline.matching.typoTolerance) count += 1;
  if (options.matching.wrongGuessCooldownMs !== baseline.matching.wrongGuessCooldownMs) count += 1;
  if (options.matching.maxGuessesPerSong !== baseline.matching.maxGuessesPerSong) count += 1;
  if (options.matching.ignoreLeadingThe !== baseline.matching.ignoreLeadingThe) count += 1;
  if (options.matching.allowAmpersandSwap !== baseline.matching.allowAmpersandSwap) count += 1;
  if (options.matching.requireFeaturedArtist !== baseline.matching.requireFeaturedArtist) count += 1;
  if (options.matching.stripEditionTags !== baseline.matching.stripEditionTags) count += 1;

  // Advanced pacing fields
  if (options.pacing.endSongEarlyMode !== baseline.pacing.endSongEarlyMode) count += 1;
  if (options.pacing.endSongEarlyThreshold !== baseline.pacing.endSongEarlyThreshold) count += 1;
  if (options.pacing.allowPlayerPass !== baseline.pacing.allowPlayerPass) count += 1;
  if (options.pacing.lockRoomAfterStart !== baseline.pacing.lockRoomAfterStart) count += 1;
  if (options.pacing.hideLiveScoresUntilSummary !== baseline.pacing.hideLiveScoresUntilSummary) count += 1;
  if (options.pacing.showStageSolvers !== baseline.pacing.showStageSolvers) count += 1;

  return {
    preset: def.preset,
    label: def.label,
    count,
  };
}
