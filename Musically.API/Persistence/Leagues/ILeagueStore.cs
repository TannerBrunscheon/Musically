using Musically.API.Contracts;

namespace Musically.API.Persistence.Leagues;

public sealed record LeagueLookupRecord(
    Guid LeagueId,
    Guid OwnerUserId,
    string Name,
    string Slug,
    LeagueMemberRole? CurrentUserRole,
    LeagueSettingsDto Settings,
    RoomOptionsDto DefaultRules,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc);

public interface ILeagueStore
{
    Task<IReadOnlyList<LeagueSummaryDto>> ListForUserAsync(
        Guid userId,
        CancellationToken cancellationToken = default);

    Task<LeagueDetailDto?> GetBySlugAsync(
        string slug,
        Guid? viewerUserId,
        CancellationToken cancellationToken = default);

    Task<LeagueDetailDto> CreateLeagueAsync(
        Guid ownerUserId,
        string name,
        string slug,
        LeagueSettingsDto settings,
        RoomOptionsDto defaultRules,
        CancellationToken cancellationToken = default);

    Task<LeagueDetailDto?> UpdateSettingsAsync(
        Guid leagueId,
        string? name,
        LeagueSettingsDto settings,
        Guid actorUserId,
        CancellationToken cancellationToken = default);

    Task<LeagueDetailDto?> UpdateDefaultRulesAsync(
        Guid leagueId,
        RoomOptionsDto defaultRules,
        Guid actorUserId,
        CancellationToken cancellationToken = default);

    Task<LeagueMemberRole?> GetMemberRoleAsync(
        Guid leagueId,
        Guid userId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<LeagueMemberDto>> ListMembersAsync(
        Guid leagueId,
        CancellationToken cancellationToken = default);

    Task<LeagueHostLookupDto?> LookupUserExactAsync(
        string query,
        CancellationToken cancellationToken = default);

    Task<bool> ConnectHostMemberAsync(
        Guid leagueId,
        Guid userId,
        CancellationToken cancellationToken = default);

    Task<bool> RemoveHostMemberAsync(
        Guid leagueId,
        Guid targetUserId,
        CancellationToken cancellationToken = default);
}
