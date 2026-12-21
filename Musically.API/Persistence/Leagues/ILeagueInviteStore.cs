using Musically.API.Contracts;

namespace Musically.API.Persistence.Leagues;

public enum InviteAcceptStatus
{
    Accepted = 0,
    NotFound = 1,
    Expired = 2,
    Revoked = 3,
    AlreadyUsed = 4
}

public sealed record InviteAcceptResult(
    InviteAcceptStatus Status,
    string? LeagueSlug = null,
    Guid? LeagueId = null);

public interface ILeagueInviteStore
{
    Task<LeagueHostInviteDto> CreateInviteAsync(
        Guid leagueId,
        string tokenHash,
        string? email,
        Guid createdByUserId,
        DateTimeOffset expiresAtUtc,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<LeagueHostInviteDto>> ListInvitesAsync(
        Guid leagueId,
        CancellationToken cancellationToken = default);

    Task<bool> RevokeInviteAsync(
        Guid leagueId,
        Guid inviteId,
        CancellationToken cancellationToken = default);

    Task<InviteAcceptResult> AcceptInviteAsync(
        string tokenHash,
        Guid acceptingUserId,
        CancellationToken cancellationToken = default);
}
