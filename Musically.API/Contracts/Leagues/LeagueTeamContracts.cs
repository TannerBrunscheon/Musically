namespace Musically.API.Contracts;

public enum LeagueTeamRole
{
    Captain = 0,
    Member = 1
}

public sealed record LeagueTeamMemberDto(
    Guid UserId,
    string DisplayName,
    LeagueTeamRole Role,
    DateTimeOffset JoinedAtUtc);

public sealed record LeagueTeamDto(
    Guid TeamId,
    Guid LeagueId,
    string Name,
    Guid? CaptainUserId,
    string? JoinCode,
    bool IsArchived,
    bool IsSoloEntity,
    DateTimeOffset CreatedAtUtc,
    IReadOnlyList<LeagueTeamMemberDto> Members);

public sealed record CreateLeagueTeamRequest(
    string? Name,
    bool JoinAsCaptain = true);

public sealed record JoinLeagueTeamRequest(
    string? JoinCode);

public sealed record AddLeagueTeamMemberRequest(
    Guid UserId,
    LeagueTeamRole Role = LeagueTeamRole.Member);

public sealed record LeaveLeagueTeamRequest(
    bool ConfirmArchive = false);

public sealed record TransferLeagueTeamCaptainRequest(
    Guid UserId);

public sealed record LeagueLeaveTeamResultDto(
    Guid TeamId,
    bool TeamArchived,
    bool RequiresArchiveConfirmation);
