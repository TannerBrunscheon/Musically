using System.Collections.Concurrent;
using Musically.API.Contracts;

namespace Musically.API.Persistence.Leagues.InMemory;

public sealed class InMemoryLeagueInviteStore(ILeagueStore leagueStore) : ILeagueInviteStore
{
    private readonly ConcurrentDictionary<string, (LeagueHostInviteDto Invite, string LeagueSlug)> _byHash = new(StringComparer.Ordinal);

    public Task<LeagueHostInviteDto> CreateInviteAsync(
        Guid leagueId,
        string tokenHash,
        string? email,
        Guid createdByUserId,
        DateTimeOffset expiresAtUtc,
        CancellationToken cancellationToken = default)
    {
        LeagueHostInviteDto dto = new(
            Guid.NewGuid(),
            leagueId,
            email,
            LeagueMemberRole.Host,
            DateTimeOffset.UtcNow,
            expiresAtUtc,
            null,
            null);
        _byHash[tokenHash] = (dto, leagueId.ToString("N"));
        return Task.FromResult(dto);
    }

    public Task<IReadOnlyList<LeagueHostInviteDto>> ListInvitesAsync(Guid leagueId, CancellationToken cancellationToken = default)
    {
        LeagueHostInviteDto[] list = _byHash.Values
            .Where(v => v.Invite.LeagueId == leagueId)
            .Select(v => v.Invite)
            .OrderByDescending(i => i.CreatedAtUtc)
            .ToArray();
        return Task.FromResult<IReadOnlyList<LeagueHostInviteDto>>(list);
    }

    public Task<bool> RevokeInviteAsync(Guid leagueId, Guid inviteId, CancellationToken cancellationToken = default)
    {
        foreach (KeyValuePair<string, (LeagueHostInviteDto Invite, string LeagueSlug)> kvp in _byHash)
        {
            if (kvp.Value.Invite.LeagueId == leagueId && kvp.Value.Invite.InviteId == inviteId &&
                kvp.Value.Invite.AcceptedAtUtc is null && kvp.Value.Invite.RevokedAtUtc is null)
            {
                _byHash[kvp.Key] = (kvp.Value.Invite with { RevokedAtUtc = DateTimeOffset.UtcNow }, kvp.Value.LeagueSlug);
                return Task.FromResult(true);
            }
        }

        return Task.FromResult(false);
    }

    public async Task<InviteAcceptResult> AcceptInviteAsync(
        string tokenHash,
        Guid acceptingUserId,
        CancellationToken cancellationToken = default)
    {
        if (!_byHash.TryGetValue(tokenHash, out (LeagueHostInviteDto Invite, string LeagueSlug) entry))
        {
            return new InviteAcceptResult(InviteAcceptStatus.NotFound);
        }

        if (entry.Invite.RevokedAtUtc.HasValue)
        {
            return new InviteAcceptResult(InviteAcceptStatus.Revoked);
        }

        if (entry.Invite.AcceptedAtUtc.HasValue)
        {
            return new InviteAcceptResult(InviteAcceptStatus.AlreadyUsed);
        }

        if (entry.Invite.ExpiresAtUtc <= DateTimeOffset.UtcNow)
        {
            return new InviteAcceptResult(InviteAcceptStatus.Expired);
        }

        _byHash[tokenHash] = (entry.Invite with { AcceptedAtUtc = DateTimeOffset.UtcNow }, entry.LeagueSlug);
        await leagueStore.ConnectHostMemberAsync(entry.Invite.LeagueId, acceptingUserId, cancellationToken);
        return new InviteAcceptResult(InviteAcceptStatus.Accepted, entry.LeagueSlug, entry.Invite.LeagueId);
    }
}
