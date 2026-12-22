import type { CompetitionFormat, RoomOptionsDto } from '@/types/game';

export const LeagueMemberRole = {
  Admin: 0,
  Host: 1,
} as const;
export type LeagueMemberRole = (typeof LeagueMemberRole)[keyof typeof LeagueMemberRole];

export const TeamRosterPolicy = {
  AdminsOnly: 0,
  CaptainsAndPlayers: 1,
} as const;
export type TeamRosterPolicy = (typeof TeamRosterPolicy)[keyof typeof TeamRosterPolicy];

export const RosterTransferPolicy = {
  Open: 0,
  AdminApprovalRequired: 1,
} as const;
export type RosterTransferPolicy = (typeof RosterTransferPolicy)[keyof typeof RosterTransferPolicy];

export interface LeagueSettingsDto {
  competitionFormat: CompetitionFormat;
  teamRosterPolicy: TeamRosterPolicy;
  rosterTransferPolicy: RosterTransferPolicy;
  maxTeamSize: number;
  leagueAutoEnroll: boolean;
  allowWalkInTeams: boolean;
  allowSoloInTeamLeague: boolean;
  allowSubs: boolean;
  requireRegisteredAccount: boolean;
  regularsEnabled: boolean;
  regularPercent: number;
  regularWindowSize: number;
  regularCountExhibitionGames: boolean;
  regularDisplayLabel: string;
  showRegularOnStage: boolean;
  seasonsEnabled?: boolean;
}

export const DEFAULT_LEAGUE_SETTINGS: LeagueSettingsDto = {
  competitionFormat: 0,
  teamRosterPolicy: TeamRosterPolicy.CaptainsAndPlayers,
  rosterTransferPolicy: RosterTransferPolicy.Open,
  maxTeamSize: 4,
  leagueAutoEnroll: true,
  allowWalkInTeams: true,
  allowSoloInTeamLeague: true,
  allowSubs: true,
  requireRegisteredAccount: false,
  regularsEnabled: true,
  regularPercent: 40,
  regularWindowSize: 10,
  regularCountExhibitionGames: true,
  regularDisplayLabel: 'Regular',
  showRegularOnStage: true,
  seasonsEnabled: false,
};

export interface LeagueSummaryDto {
  leagueId: string;
  ownerUserId: string;
  name: string;
  slug: string;
  currentUserRole: LeagueMemberRole | null;
  settings: LeagueSettingsDto;
  createdAtUtc: string;
  updatedAtUtc: string;
}

export interface LeagueDetailDto extends LeagueSummaryDto {
  defaultRules: RoomOptionsDto;
}

export interface LeagueMemberDto {
  userId: string;
  displayName: string;
  role: LeagueMemberRole;
  joinedAtUtc: string;
}

export interface LeagueHostInviteDto {
  inviteId: string;
  leagueId: string;
  email: string | null;
  role: LeagueMemberRole;
  createdAtUtc: string;
  expiresAtUtc: string;
  acceptedAtUtc: string | null;
  revokedAtUtc: string | null;
}

export interface CreatedLeagueHostInviteDto {
  invite: LeagueHostInviteDto;
  inviteToken: string;
}

export interface LeagueHostLookupDto {
  userId: string;
  displayName: string;
}

export const LeagueTeamRole = {
  Captain: 0,
  Member: 1,
} as const;
export type LeagueTeamRole = (typeof LeagueTeamRole)[keyof typeof LeagueTeamRole];

export interface LeagueTeamMemberDto {
  userId: string;
  displayName: string;
  role: LeagueTeamRole;
  joinedAtUtc: string;
}

export interface LeagueTeamDto {
  teamId: string;
  leagueId: string;
  name: string;
  captainUserId: string | null;
  joinCode: string | null;
  isArchived: boolean;
  isSoloEntity: boolean;
  createdAtUtc: string;
  members: LeagueTeamMemberDto[];
}

export interface LeagueLeaveTeamResultDto {
  teamId: string;
  teamArchived: boolean;
  requiresArchiveConfirmation: boolean;
}

export interface LeagueRecentMatchDto {
  roomCode: string;
  countsTowardStandings: boolean;
  competitionFormat: CompetitionFormat;
  entryCount: number;
  winnerName: string | null;
  winnerPoints: number;
  playedAtUtc: string;
  seasonId?: string | null;
  isVoided?: boolean;
  voidReason?: string | null;
  voidedAtUtc?: string | null;
}

export interface LeagueStandingsMemberDto {
  userId: string;
  displayName: string;
  role: LeagueTeamRole;
  isRegular: boolean;
  regularLabel: string | null;
}

export interface LeagueStandingsEntryDto {
  entityId: string;
  entityType: number;
  entityName: string;
  rank: number;
  gamesPlayed: number;
  wins: number;
  firstPlaceFinishes: number;
  totalPoints: number;
  averagePoints: number;
  isRegular: boolean;
  regularLabel: string | null;
  isSoloEntity: boolean;
  activeMembers: LeagueStandingsMemberDto[];
}

export interface LeagueStandingsResponseDto {
  leagueId: string;
  competitionFormat: CompetitionFormat;
  completedStandingsGames: number;
  completedRegularWindowGames: number;
  regularsEnabled: boolean;
  regularDisplayLabel: string;
  entries: LeagueStandingsEntryDto[];
}
