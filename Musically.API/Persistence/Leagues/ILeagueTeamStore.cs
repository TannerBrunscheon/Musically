using Musically.API.Contracts;

namespace Musically.API.Persistence.Leagues;

public enum TeamJoinStatus
{
    Joined = 0,
    TeamNotFound = 1,
    TeamArchived = 2,
    TeamFull = 3,
    AlreadyOnTeam = 4,
    TransferRequiresApproval = 5
}

public sealed record TeamJoinResult(
    TeamJoinStatus Status,
    LeagueTeamDto? Team = null);

public enum TeamLeaveStatus
{
    Left = 0,
    TeamNotFound = 1,
    NotAMember = 2,
    ArchiveConfirmationRequired = 3
}

public sealed record TeamLeaveResult(
    TeamLeaveStatus Status,
    bool TeamArchived = false);

public interface ILeagueTeamStore
{
    Task<IReadOnlyList<LeagueTeamDto>> ListTeamsAsync(
        Guid leagueId,
        Guid? viewerUserId,
        bool viewerIsAdmin,
        CancellationToken cancellationToken = default);

    Task<LeagueTeamDto> CreateTeamAsync(
        Guid leagueId,
        string name,
        Guid? captainUserId,
        string joinCode,
        bool isSoloEntity = false,
        CancellationToken cancellationToken = default);

    Task<TeamJoinResult> JoinTeamByCodeAsync(
        Guid leagueId,
        string joinCode,
        Guid userId,
        int maxTeamSize,
        RosterTransferPolicy transferPolicy,
        CancellationToken cancellationToken = default);

    Task<TeamJoinStatus> AddMemberAsync(
        Guid leagueId,
        Guid teamId,
        Guid userId,
        LeagueTeamRole role,
        int maxTeamSize,
        CancellationToken cancellationToken = default);

    Task<TeamLeaveResult> LeaveTeamAsync(
        Guid leagueId,
        Guid teamId,
        Guid userId,
        bool confirmArchive,
        CancellationToken cancellationToken = default);

    Task<bool> SetTeamArchivedAsync(
        Guid leagueId,
        Guid teamId,
        bool isArchived,
        CancellationToken cancellationToken = default);

    Task<bool> TransferCaptainAsync(
        Guid leagueId,
        Guid teamId,
        Guid newCaptainUserId,
        CancellationToken cancellationToken = default);

    Task<LeagueTeamDto?> GetActiveTeamForUserAsync(
        Guid leagueId,
        Guid userId,
        CancellationToken cancellationToken = default);
}
