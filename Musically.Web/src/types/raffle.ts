export enum RaffleTicketStatus {
  Active = 0,
  WonPendingClaim = 1,
  Claimed = 2,
  HandedOut = 3,
  Voided = 4,
}

export enum RaffleDrawStatus {
  Idle = 0,
  Spinning = 1,
  PendingClaim = 2,
  Claimed = 3,
  HandedOut = 4,
  Voided = 5,
}

export interface RaffleRuleConfigDto {
  ruleKey: string;
  enabled: boolean;
  ticketsAwarded: number;
  suffix?: string | null;
  priority: number;
}

export interface RaffleOptionsDto {
  enabled: boolean;
  rules?: readonly RaffleRuleConfigDto[] | null;
}

export interface RaffleTicketDto {
  ticketNumber: number;
  playerId: string;
  displayName: string;
  ruleKey: string;
  reasonLabel: string;
  gameRoundNumber: number;
  songNumber: number;
  status: RaffleTicketStatus;
  teamId?: string | null;
}

export interface RaffleDrawPublicDto {
  drawId: string;
  status: RaffleDrawStatus;
  eligibleTicketCount: number;
  eligiblePlayerCount: number;
  spinDurationMs: number;
  spinSeed: number;
  winningTicketNumber?: number | null;
  winnerPlayerId?: string | null;
  winnerDisplayName?: string | null;
  winnerReasonLabel?: string | null;
  winnerTeamId?: string | null;
}

export interface RaffleTicketAwardNotificationDto {
  tickets: RaffleTicketDto[];
  totalActiveTickets: number;
  summaryMessage: string;
}

export interface RaffleHostLedgerDto {
  tickets: RaffleTicketDto[];
  excludedPlayerIds: string[];
  excludedTeamIds: string[];
  eligibleTicketCount: number;
  eligiblePlayerCount: number;
  activeDraw: RaffleDrawPublicDto | null;
}

