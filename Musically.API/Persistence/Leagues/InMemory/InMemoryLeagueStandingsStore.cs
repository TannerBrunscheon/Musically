using System.Collections.Concurrent;
using Musically.API.Contracts;

namespace Musically.API.Persistence.Leagues.InMemory;

public sealed class InMemoryLeagueStandingsStore : ILeagueStandingsStore
{
    private readonly ConcurrentDictionary<(string RoomCode, LeagueEntityType EntityType, Guid EntityId), LeagueMatchResultFact> _facts = new();

    public Task PersistMatchResultsAsync(
        IReadOnlyList<LeagueMatchResultFact> facts,
        CancellationToken cancellationToken = default)
    {
        foreach (LeagueMatchResultFact fact in facts)
        {
            _facts.TryAdd((fact.RoomCode, fact.EntityType, fact.EntityId), fact);
        }

        return Task.CompletedTask;
    }

    public void SetMatchVoided(Guid leagueId, string roomCode, bool isVoided, string? reason, DateTimeOffset? voidedAtUtc)
    {
        foreach (KeyValuePair<(string RoomCode, LeagueEntityType EntityType, Guid EntityId), LeagueMatchResultFact> kvp in _facts)
        {
            if (kvp.Value.LeagueId == leagueId && string.Equals(kvp.Value.RoomCode, roomCode, StringComparison.OrdinalIgnoreCase))
            {
                _facts[kvp.Key] = kvp.Value with
                {
                    IsVoided = isVoided,
                    VoidReason = isVoided ? reason : null,
                    VoidedAtUtc = isVoided ? voidedAtUtc : null
                };
            }
        }
    }

    public void AttachSeasonToMatches(Guid leagueId, Guid seasonId, string? roomCode = null)
    {
        foreach (KeyValuePair<(string RoomCode, LeagueEntityType EntityType, Guid EntityId), LeagueMatchResultFact> kvp in _facts)
        {
            if (kvp.Value.LeagueId != leagueId)
            {
                continue;
            }

            if (roomCode is not null)
            {
                if (string.Equals(kvp.Value.RoomCode, roomCode, StringComparison.OrdinalIgnoreCase))
                {
                    _facts[kvp.Key] = kvp.Value with { SeasonId = seasonId };
                }
            }
            else if (kvp.Value.SeasonId is null)
            {
                _facts[kvp.Key] = kvp.Value with { SeasonId = seasonId };
            }
        }
    }

    public IReadOnlyList<LeagueMatchResultFact> GetAllForLeague(Guid leagueId) =>
        _facts.Values.Where(f => f.LeagueId == leagueId).ToArray();

    public Task<IReadOnlyList<LeagueRecentMatchDto>> ListRecentMatchesAsync(
        Guid leagueId,
        int limit = 20,
        CancellationToken cancellationToken = default)
    {
        LeagueRecentMatchDto[] list = _facts.Values
            .Where(f => f.LeagueId == leagueId)
            .GroupBy(f => f.RoomCode)
            .Select(g =>
            {
                LeagueMatchResultFact winner = g.OrderBy(f => f.FinalRank).ThenByDescending(f => f.FinalPoints).First();
                return new LeagueRecentMatchDto(
                    g.Key,
                    g.Any(f => f.CountsTowardStandings),
                    winner.CompetitionFormat,
                    g.Count(),
                    winner.EntityName,
                    winner.FinalPoints,
                    g.Max(f => f.PlayedAtUtc),
                    winner.SeasonId,
                    g.Any(f => f.IsVoided),
                    g.FirstOrDefault(f => f.IsVoided)?.VoidReason,
                    g.Where(f => f.VoidedAtUtc.HasValue).Select(f => f.VoidedAtUtc).Max());
            })
            .OrderByDescending(m => m.PlayedAtUtc)
            .Take(Math.Clamp(limit, 1, 100))
            .ToArray();
        return Task.FromResult<IReadOnlyList<LeagueRecentMatchDto>>(list);
    }

    public Task<LeagueStandingsResponseDto> GetStandingsAsync(
        LeagueDetailDto league,
        CancellationToken cancellationToken = default)
    {
        LeagueMatchResultFact[] facts = _facts.Values
            .Where(f => f.LeagueId == league.LeagueId)
            .ToArray();

        LeagueStandingsResponseDto response = LeagueStandingsAggregator.Build(
            league,
            facts,
            new Dictionary<Guid, IReadOnlyList<LeagueStandingsMemberSource>>());

        return Task.FromResult(response);
    }
}
