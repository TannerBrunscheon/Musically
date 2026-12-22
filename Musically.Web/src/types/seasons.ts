import type { CompetitionFormat } from '@/types/game';
import type { LeagueRecentMatchDto, LeagueStandingsMemberDto, LeagueTeamRole } from '@/types/leagues';

export const SeasonStatus = {
  RegistrationOpen: 0,
  Active: 1,
  Archived: 2,
} as const;
export type SeasonStatus = (typeof SeasonStatus)[keyof typeof SeasonStatus];

export const SeasonScoringMode = {
  Cumulative: 0,
  NightlyPlacementPoints: 1,
} as const;
export type SeasonScoringMode = (typeof SeasonScoringMode)[keyof typeof SeasonScoringMode];

export const SeasonTiebreaker = {
  MatchWins: 0,
  HighestSingleMatchScore: 1,
  AverageScore: 2,
} as const;
export type SeasonTiebreaker = (typeof SeasonTiebreaker)[keyof typeof SeasonTiebreaker];

export const SeasonRosterCarryOver = {
  CarryOver: 0,
  FreshRegistration: 1,
} as const;
export type SeasonRosterCarryOver = (typeof SeasonRosterCarryOver)[keyof typeof SeasonRosterCarryOver];

export const SeasonRosterStatus = {
  Active: 0,
  Withdrawn: 1,
} as const;
export type SeasonRosterStatus = (typeof SeasonRosterStatus)[keyof typeof SeasonRosterStatus];

export interface SeasonRulesDto {
  scoringMode: SeasonScoringMode;
  placementPoints: number[];
  beyondTablePoints: number;
  dropLowestWeeks: number;
  tiebreakers: SeasonTiebreaker[];
  defaultRosterCarryOver: SeasonRosterCarryOver;
}

export const DEFAULT_SEASON_RULES: SeasonRulesDto = {
  scoringMode: SeasonScoringMode.Cumulative,
  placementPoints: [10, 7, 5, 4, 3, 2, 1],
  beyondTablePoints: 0,
  dropLowestWeeks: 0,
  tiebreakers: [
    SeasonTiebreaker.MatchWins,
    SeasonTiebreaker.HighestSingleMatchScore,
    SeasonTiebreaker.AverageScore,
  ],
  defaultRosterCarryOver: SeasonRosterCarryOver.CarryOver,
};

export interface SeasonChampionDto {
  seasonId: string;
  leagueId: string;
  seasonNumber: number;
  seasonName: string;
  entityType: number;
  entityId: string;
  entityName: string;
  finalPoints: number;
  awardedAtUtc: string;
  memberUserIds: string[];
}

export interface ProfileSeasonTrophyDto {
  seasonId: string;
  leagueId: string;
  leagueName: string;
  leagueSlug: string;
  seasonNumber: number;
  seasonName: string;
  entityType: number;
  entityId: string;
  entityName: string;
  finalPoints: number;
  awardedAtUtc: string;
}

export interface SeasonSummaryDto {
  seasonId: string;
  leagueId: string;
  seasonNumber: number;
  name: string;
  status: SeasonStatus;
  rules: SeasonRulesDto;
  rulesLocked: boolean;
  rulesLockedAtUtc: string | null;
  startsAtUtc: string | null;
  endsAtUtc: string | null;
  targetWeeks: number | null;
  createdAtUtc: string;
  activatedAtUtc: string | null;
  archivedAtUtc: string | null;
  countedMatches: number;
  rosterCount: number;
  champions: SeasonChampionDto[];
}

export interface SeasonRosterMemberDto {
  userId: string;
  displayName: string;
  role: LeagueTeamRole;
  joinedAtUtc: string;
}

export interface SeasonRosterEntryDto {
  seasonId: string;
  entityType: number;
  entityId: string;
  entityName: string;
  isSoloEntity: boolean;
  status: SeasonRosterStatus;
  members: SeasonRosterMemberDto[];
  updatedAtUtc: string;
}

export interface SeasonStandingsEntryDto {
  entityId: string;
  entityType: number;
  entityName: string;
  rank: number;
  gamesPlayed: number;
  wins: number;
  rawTotalPoints: number;
  seasonPoints: number;
  highestSingleMatchScore: number;
  averagePoints: number;
  droppedMatchesCount: number;
  isRegular: boolean;
  regularLabel: string | null;
  isSoloEntity: boolean;
  activeMembers: LeagueStandingsMemberDto[];
}

export interface SeasonStandingsResponseDto {
  seasonId: string;
  leagueId: string;
  seasonNumber: number;
  seasonName: string;
  status: SeasonStatus;
  competitionFormat: CompetitionFormat;
  rules: SeasonRulesDto;
  rulesLocked: boolean;
  completedCountedMatches: number;
  keptMatchesCount: number;
  completedRegularWindowGames: number;
  regularsEnabled: boolean;
  regularDisplayLabel: string;
  entries: SeasonStandingsEntryDto[];
}

export interface SeasonDetailDto {
  season: SeasonSummaryDto;
  standings: SeasonStandingsResponseDto;
  roster: SeasonRosterEntryDto[];
  matches: LeagueRecentMatchDto[];
}

export interface SeasonOverviewDto {
  seasonsEnabled: boolean;
  defaultSeasonRules: SeasonRulesDto;
  openSeason: SeasonDetailDto | null;
  seasons: SeasonSummaryDto[];
  defendingChampions: SeasonChampionDto[];
}
