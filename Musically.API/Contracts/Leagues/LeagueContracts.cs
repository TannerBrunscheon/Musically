namespace Musically.API.Contracts;

public enum LeagueMemberRole
{
    Admin = 0,
    Host = 1
}

public enum TeamRosterPolicy
{
    AdminsOnly = 0,
    CaptainsAndPlayers = 1
}

public enum RosterTransferPolicy
{
    Open = 0,
    AdminApprovalRequired = 1
}

public enum LeagueEntityType
{
    Player = 0,
    Team = 1
}

public sealed record LeagueSettingsDto(
    CompetitionFormat CompetitionFormat = CompetitionFormat.Solo,
    TeamRosterPolicy TeamRosterPolicy = TeamRosterPolicy.CaptainsAndPlayers,
    RosterTransferPolicy RosterTransferPolicy = RosterTransferPolicy.Open,
    int MaxTeamSize = 4,
    bool LeagueAutoEnroll = true,
    bool AllowWalkInTeams = true,
    bool AllowSoloInTeamLeague = true,
    bool AllowSubs = true,
    bool RequireRegisteredAccount = false,
    bool RegularsEnabled = true,
    int RegularPercent = 40,
    int RegularWindowSize = 10,
    bool RegularCountExhibitionGames = true,
    string RegularDisplayLabel = "Regular",
    bool ShowRegularOnStage = true,
    bool SeasonsEnabled = false)
{
    public static LeagueSettingsDto Default { get; } = new();
}

public sealed record LeagueSummaryDto(
    Guid LeagueId,
    Guid OwnerUserId,
    string Name,
    string Slug,
    LeagueMemberRole? CurrentUserRole,
    LeagueSettingsDto Settings,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc);

public sealed record LeagueDetailDto(
    Guid LeagueId,
    Guid OwnerUserId,
    string Name,
    string Slug,
    LeagueMemberRole? CurrentUserRole,
    LeagueSettingsDto Settings,
    RoomOptionsDto DefaultRules,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc);

public sealed record LeagueMemberDto(
    Guid UserId,
    string DisplayName,
    LeagueMemberRole Role,
    DateTimeOffset JoinedAtUtc);

public sealed record LeagueHostInviteDto(
    Guid InviteId,
    Guid LeagueId,
    string? Email,
    LeagueMemberRole Role,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset ExpiresAtUtc,
    DateTimeOffset? AcceptedAtUtc,
    DateTimeOffset? RevokedAtUtc);

public sealed record CreatedLeagueHostInviteDto(
    LeagueHostInviteDto Invite,
    string InviteToken);

public sealed record LeagueHostLookupDto(
    Guid UserId,
    string DisplayName);

public sealed record CreateLeagueRequest(
    string? Name,
    string? Slug = null,
    LeagueSettingsDto? Settings = null,
    RoomOptionsDto? DefaultRules = null);

public sealed record UpdateLeagueSettingsRequest(
    string? Name = null,
    LeagueSettingsDto? Settings = null);

public sealed record UpdateLeagueDefaultRulesRequest(
    RoomOptionsDto? DefaultRules = null);

public sealed record CreateLeagueHostInviteRequest(
    string? Email = null,
    int ExpiresInDays = 7);

public sealed record ConnectLeagueHostRequest(
    Guid UserId);

public sealed record AcceptLeagueHostInviteRequest(
    string? Token);

public sealed record LeagueRecentMatchDto(
    string RoomCode,
    bool CountsTowardStandings,
    CompetitionFormat CompetitionFormat,
    int EntryCount,
    string? WinnerName,
    int WinnerPoints,
    DateTimeOffset PlayedAtUtc,
    Guid? SeasonId = null,
    bool IsVoided = false,
    string? VoidReason = null,
    DateTimeOffset? VoidedAtUtc = null);

public sealed record LeagueStandingsMemberDto(
    Guid UserId,
    string DisplayName,
    LeagueTeamRole Role,
    bool IsRegular,
    string? RegularLabel);

public sealed record LeagueStandingsEntryDto(
    Guid EntityId,
    LeagueEntityType EntityType,
    string EntityName,
    int Rank,
    int GamesPlayed,
    int Wins,
    int FirstPlaceFinishes,
    long TotalPoints,
    int AveragePoints,
    bool IsRegular,
    string? RegularLabel,
    bool IsSoloEntity,
    IReadOnlyList<LeagueStandingsMemberDto> ActiveMembers);

public sealed record LeagueStandingsResponseDto(
    Guid LeagueId,
    CompetitionFormat CompetitionFormat,
    int CompletedStandingsGames,
    int CompletedRegularWindowGames,
    bool RegularsEnabled,
    string RegularDisplayLabel,
    IReadOnlyList<LeagueStandingsEntryDto> Entries);
