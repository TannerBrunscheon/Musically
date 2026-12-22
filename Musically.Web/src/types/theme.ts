export enum ThemeRevealTiming {
  OnSolve = 0,
  EndOfRound = 1,
  Never = 2,
}

export enum ThemeRewardType {
  BonusPoints = 0,
  RaffleTickets = 1,
}

export interface ThemeRulesDto {
  hidePlaylistNames: boolean;
  defaultRewardType: ThemeRewardType;
  defaultBonusPoints: number;
  defaultRaffleTickets: number;
  revealTiming: ThemeRevealTiming;
  closeThemeGuessesOnSolve: boolean;
}

export const DEFAULT_THEME_RULES: ThemeRulesDto = {
  hidePlaylistNames: true,
  defaultRewardType: ThemeRewardType.BonusPoints,
  defaultBonusPoints: 500,
  defaultRaffleTickets: 1,
  revealTiming: ThemeRevealTiming.EndOfRound,
  closeThemeGuessesOnSolve: true,
};

export interface RoundThemeConfigDto {
  isThemeRound: boolean;
  secretThemeAnswer?: string | null;
  revealTimingOverride?: ThemeRevealTiming | null;
  rewardTypeOverride?: ThemeRewardType | null;
}

export interface ThemeGuessDto {
  guessId: string;
  gameRoundNumber: number;
  songNumber: number;
  playerId: string;
  displayName: string;
  teamId?: string | null;
  teamName?: string | null;
  guessText: string;
  submittedAtUtc: string;
  isWinner: boolean;
  bonusPointsAwarded: number;
  raffleTicketsAwarded: number;
}

export interface RoundThemeStateDto {
  gameRoundNumber: number;
  isThemeRound: boolean;
  guessesOpen: boolean;
  hasAnyWinner: boolean;
  revealedThemeAnswer?: string | null;
  effectiveRevealTiming: ThemeRevealTiming;
  effectiveRewardType: ThemeRewardType;
  effectiveBonusPoints: number;
  effectiveRaffleTickets: number;
  winnerPlayerIds: string[];
  winnerTeamIds: string[];
  canUndoWinners: boolean;
  hasCallerGuessedCurrentSong: boolean;
}

