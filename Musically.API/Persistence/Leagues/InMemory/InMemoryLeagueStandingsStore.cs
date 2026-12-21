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
                    g.Max(f => f.PlayedAtUtc));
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
