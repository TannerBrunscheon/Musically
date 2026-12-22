using Musically.API.Contracts;

namespace Musically.API.Persistence.Leagues;

public sealed record SeasonCreateResult(
    bool Succeeded,
    SeasonSummaryDto? Season = null,
    string? ErrorCode = null,
    string? ErrorMessage = null);

public sealed record SeasonMutationResult(
    bool Succeeded,
    SeasonSummaryDto? Season = null,
    string? ErrorCode = null,
    string? ErrorMessage = null);

public interface ISeasonStore
{
    Task<SeasonRulesDto> GetDefaultSeasonRulesAsync(
        Guid leagueId,
        CancellationToken cancellationToken = default);

    Task<SeasonRulesDto> UpdateDefaultSeasonRulesAsync(
        Guid leagueId,
        SeasonRulesDto rules,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SeasonSummaryDto>> ListSeasonsAsync(
        Guid leagueId,
        CancellationToken cancellationToken = default);

    Task<SeasonSummaryDto?> GetOpenSeasonAsync(
        Guid leagueId,
        CancellationToken cancellationToken = default);

    Task<SeasonDetailDto?> GetSeasonDetailAsync(
        LeagueDetailDto league,
        Guid seasonId,
        CancellationToken cancellationToken = default);

    Task<SeasonCreateResult> CreateSeasonAsync(
        LeagueDetailDto league,
        CreateSeasonRequest request,
        CancellationToken cancellationToken = default);

    Task<SeasonMutationResult> UpdateSeasonRulesAsync(
        Guid leagueId,
        Guid seasonId,
        UpdateSeasonRulesRequest request,
        CancellationToken cancellationToken = default);

    Task<SeasonMutationResult> ActivateSeasonAsync(
        Guid leagueId,
        Guid seasonId,
        CancellationToken cancellationToken = default);

    Task<SeasonMutationResult> ArchiveSeasonAsync(
        LeagueDetailDto league,
        Guid seasonId,
        CancellationToken cancellationToken = default);

    Task<bool> RegisterRosterEntityAsync(
        LeagueDetailDto league,
        Guid seasonId,
        LeagueEntityType entityType,
        Guid entityId,
        string entityName,
        bool isSoloEntity,
        IReadOnlyList<SeasonRosterMemberDto> members,
        CancellationToken cancellationToken = default);

    Task SyncOpenSeasonRosterForTeamAsync(
        Guid leagueId,
        Guid teamId,
        CancellationToken cancellationToken = default);

    Task<Guid?> AttachAndLockOnMatchCompletedAsync(
        LeagueDetailDto league,
        string roomCode,
        bool countsTowardStandings,
        IReadOnlyList<LeagueMatchResultFact> facts,
        CancellationToken cancellationToken = default);

    Task<bool> SetMatchVoidedAsync(
        Guid leagueId,
        string roomCode,
        bool isVoided,
        string? reason,
        Guid actorUserId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SeasonChampionDto>> ListDefendingChampionsAsync(
        Guid leagueId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ProfileSeasonTrophyDto>> ListProfileTrophiesAsync(
        Guid userId,
        CancellationToken cancellationToken = default);
}
