using System.Collections.Concurrent;
using Musically.API.Contracts;
using Musically.API.Game;

namespace Musically.API.Persistence.Leagues.InMemory;

public sealed class InMemoryLeagueStore : ILeagueStore
{
    private readonly ConcurrentDictionary<Guid, LeagueDetailDto> _leagues = new();
    private readonly ConcurrentDictionary<(Guid LeagueId, Guid UserId), LeagueMemberDto> _members = new();

    public Task<IReadOnlyList<LeagueSummaryDto>> ListForUserAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        LeagueSummaryDto[] results = _members.Values
            .Where(m => m.UserId == userId)
            .Join(_leagues.Values, _ => true, _ => true, (_, l) => l)
            .DistinctBy(l => l.LeagueId)
            .Where(l => _members.ContainsKey((l.LeagueId, userId)))
            .Select(l => new LeagueSummaryDto(
                l.LeagueId,
                l.OwnerUserId,
                l.Name,
                l.Slug,
                _members[(l.LeagueId, userId)].Role,
                l.Settings,
                l.CreatedAtUtc,
                l.UpdatedAtUtc))
            .OrderByDescending(l => l.UpdatedAtUtc)
            .ToArray();

        return Task.FromResult<IReadOnlyList<LeagueSummaryDto>>(results);
    }

    public Task<LeagueDetailDto?> GetBySlugAsync(string slug, Guid? viewerUserId, CancellationToken cancellationToken = default)
    {
        LeagueDetailDto? found = _leagues.Values.FirstOrDefault(l =>
            string.Equals(l.Slug, slug, StringComparison.OrdinalIgnoreCase));
        if (found is null)
        {
            return Task.FromResult<LeagueDetailDto?>(null);
        }

        LeagueMemberRole? role = viewerUserId.HasValue && _members.TryGetValue((found.LeagueId, viewerUserId.Value), out LeagueMemberDto? member)
            ? member.Role
            : null;
        return Task.FromResult<LeagueDetailDto?>(found with { CurrentUserRole = role });
    }

    public Task<LeagueDetailDto> CreateLeagueAsync(
        Guid ownerUserId,
        string name,
        string slug,
        LeagueSettingsDto settings,
        RoomOptionsDto defaultRules,
        CancellationToken cancellationToken = default)
    {
        if (_leagues.Values.Any(l => string.Equals(l.Slug, slug, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException($"League slug '{slug}' is already taken.");
        }

        DateTimeOffset now = DateTimeOffset.UtcNow;
        LeagueDetailDto created = new(
            Guid.NewGuid(),
            ownerUserId,
            name,
            slug,
            LeagueMemberRole.Admin,
            settings,
            RoomOptionsNormalizer.NormalizeOptions(defaultRules),
            now,
            now);

        _leagues[created.LeagueId] = created;
        _members[(created.LeagueId, ownerUserId)] = new LeagueMemberDto(ownerUserId, "Owner", LeagueMemberRole.Admin, now);
        return Task.FromResult(created);
    }

    public Task<LeagueDetailDto?> UpdateSettingsAsync(
        Guid leagueId,
        string? name,
        LeagueSettingsDto settings,
        Guid actorUserId,
        CancellationToken cancellationToken = default)
    {
        if (!_leagues.TryGetValue(leagueId, out LeagueDetailDto? existing))
        {
            return Task.FromResult<LeagueDetailDto?>(null);
        }

        LeagueDetailDto updated = existing with
        {
            Name = string.IsNullOrWhiteSpace(name) ? existing.Name : name.Trim(),
            Settings = settings,
            UpdatedAtUtc = DateTimeOffset.UtcNow,
            CurrentUserRole = _members.TryGetValue((leagueId, actorUserId), out LeagueMemberDto? m) ? m.Role : null
        };
        _leagues[leagueId] = updated;
        return Task.FromResult<LeagueDetailDto?>(updated);
    }

    public Task<LeagueDetailDto?> UpdateDefaultRulesAsync(
        Guid leagueId,
        RoomOptionsDto defaultRules,
        Guid actorUserId,
        CancellationToken cancellationToken = default)
    {
        if (!_leagues.TryGetValue(leagueId, out LeagueDetailDto? existing))
        {
            return Task.FromResult<LeagueDetailDto?>(null);
        }

        LeagueDetailDto updated = existing with
        {
            DefaultRules = RoomOptionsNormalizer.NormalizeOptions(defaultRules),
            UpdatedAtUtc = DateTimeOffset.UtcNow,
            CurrentUserRole = _members.TryGetValue((leagueId, actorUserId), out LeagueMemberDto? m) ? m.Role : null
        };
        _leagues[leagueId] = updated;
        return Task.FromResult<LeagueDetailDto?>(updated);
    }

    public Task<LeagueMemberRole?> GetMemberRoleAsync(Guid leagueId, Guid userId, CancellationToken cancellationToken = default) =>
        Task.FromResult(_members.TryGetValue((leagueId, userId), out LeagueMemberDto? m) ? m.Role : (LeagueMemberRole?)null);

    public Task<IReadOnlyList<LeagueMemberDto>> ListMembersAsync(Guid leagueId, CancellationToken cancellationToken = default)
    {
        LeagueMemberDto[] list = _members
            .Where(kvp => kvp.Key.LeagueId == leagueId)
            .Select(kvp => kvp.Value)
            .OrderBy(m => m.Role)
            .ThenBy(m => m.DisplayName, StringComparer.Ordinal)
            .ToArray();
        return Task.FromResult<IReadOnlyList<LeagueMemberDto>>(list);
    }

    public Task<LeagueHostLookupDto?> LookupUserExactAsync(string query, CancellationToken cancellationToken = default) =>
        Task.FromResult<LeagueHostLookupDto?>(null);

    public Task<bool> ConnectHostMemberAsync(Guid leagueId, Guid userId, CancellationToken cancellationToken = default) =>
        Task.FromResult(_members.TryAdd((leagueId, userId), new LeagueMemberDto(userId, "Host", LeagueMemberRole.Host, DateTimeOffset.UtcNow)));

    public Task<bool> RemoveHostMemberAsync(Guid leagueId, Guid targetUserId, CancellationToken cancellationToken = default)
    {
        if (!_leagues.TryGetValue(leagueId, out LeagueDetailDto? league) || league.OwnerUserId == targetUserId)
        {
            return Task.FromResult(false);
        }

        return Task.FromResult(_members.TryRemove((leagueId, targetUserId), out _));
    }
}
