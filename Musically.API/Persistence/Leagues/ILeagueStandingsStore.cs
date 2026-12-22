using Musically.API.Contracts;

namespace Musically.API.Persistence.Leagues;

public sealed record LeagueMatchResultFact(
    string RoomCode,
    Guid LeagueId,
    bool CountsTowardStandings,
    CompetitionFormat CompetitionFormat,
    LeagueEntityType EntityType,
    Guid EntityId,
    string EntityName,
    int FinalPoints,
    int FinalRank,
    DateTimeOffset PlayedAtUtc,
    IReadOnlyList<Guid> ParticipantUserIds,
    bool IsSoloEntity = false,
    Guid? SeasonId = null,
    bool IsVoided = false,
    string? VoidReason = null,
    DateTimeOffset? VoidedAtUtc = null);

public interface ILeagueStandingsStore
{
    Task PersistMatchResultsAsync(
        IReadOnlyList<LeagueMatchResultFact> facts,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<LeagueRecentMatchDto>> ListRecentMatchesAsync(
        Guid leagueId,
        int limit = 20,
        CancellationToken cancellationToken = default);

    Task<LeagueStandingsResponseDto> GetStandingsAsync(
        LeagueDetailDto league,
        CancellationToken cancellationToken = default);
}
