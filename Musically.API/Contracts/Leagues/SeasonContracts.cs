namespace Musically.API.Contracts;

public enum SeasonStatus
{
    RegistrationOpen = 0,
    Active = 1,
    Archived = 2
}

public enum SeasonScoringMode
{
    Cumulative = 0,
    NightlyPlacementPoints = 1
}

public enum SeasonTiebreaker
{
    MatchWins = 0,
    HighestSingleMatchScore = 1,
    AverageScore = 2
}

public enum SeasonRosterCarryOver
{
    CarryOver = 0,
    FreshRegistration = 1
}

public enum SeasonRosterStatus
{
    Active = 0,
    Withdrawn = 1
}

public sealed record SeasonRulesDto(
    SeasonScoringMode ScoringMode = SeasonScoringMode.Cumulative,
    IReadOnlyList<int>? PlacementPoints = null,
    int BeyondTablePoints = 0,
    int DropLowestWeeks = 0,
    IReadOnlyList<SeasonTiebreaker>? Tiebreakers = null,
    SeasonRosterCarryOver DefaultRosterCarryOver = SeasonRosterCarryOver.CarryOver)
{
    public static readonly IReadOnlyList<int> DefaultPlacementPoints = [10, 7, 5, 4, 3, 2, 1];
    public static readonly IReadOnlyList<SeasonTiebreaker> DefaultTiebreakers =
    [
        SeasonTiebreaker.MatchWins,
        SeasonTiebreaker.HighestSingleMatchScore,
        SeasonTiebreaker.AverageScore
    ];

    public static SeasonRulesDto Default { get; } = new(
        SeasonScoringMode.Cumulative,
        DefaultPlacementPoints,
        0,
        0,
        DefaultTiebreakers,
        SeasonRosterCarryOver.CarryOver);
}

public sealed record SeasonSummaryDto(
    Guid SeasonId,
    Guid LeagueId,
    int SeasonNumber,
    string Name,
    SeasonStatus Status,
    SeasonRulesDto Rules,
    bool RulesLocked,
    DateTimeOffset? RulesLockedAtUtc,
    DateTimeOffset? StartsAtUtc,
    DateTimeOffset? EndsAtUtc,
    int? TargetWeeks,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? ActivatedAtUtc,
    DateTimeOffset? ArchivedAtUtc,
    int CountedMatches,
    int RosterCount,
    IReadOnlyList<SeasonChampionDto> Champions);

public sealed record SeasonRosterMemberDto(
    Guid UserId,
    string DisplayName,
    LeagueTeamRole Role,
    DateTimeOffset JoinedAtUtc);

public sealed record SeasonRosterEntryDto(
    Guid SeasonId,
    LeagueEntityType EntityType,
    Guid EntityId,
    string EntityName,
    bool IsSoloEntity,
    SeasonRosterStatus Status,
    IReadOnlyList<SeasonRosterMemberDto> Members,
    DateTimeOffset UpdatedAtUtc);

public sealed record SeasonChampionDto(
    Guid SeasonId,
    Guid LeagueId,
    int SeasonNumber,
    string SeasonName,
    LeagueEntityType EntityType,
    Guid EntityId,
    string EntityName,
    long FinalPoints,
    DateTimeOffset AwardedAtUtc,
    IReadOnlyList<Guid> MemberUserIds);

public sealed record ProfileSeasonTrophyDto(
    Guid SeasonId,
    Guid LeagueId,
    string LeagueName,
    string LeagueSlug,
    int SeasonNumber,
    string SeasonName,
    LeagueEntityType EntityType,
    Guid EntityId,
    string EntityName,
    long FinalPoints,
    DateTimeOffset AwardedAtUtc);

public sealed record SeasonStandingsEntryDto(
    Guid EntityId,
    LeagueEntityType EntityType,
    string EntityName,
    int Rank,
    int GamesPlayed,
    int Wins,
    long RawTotalPoints,
    long SeasonPoints,
    int HighestSingleMatchScore,
    int AveragePoints,
    int DroppedMatchesCount,
    bool IsRegular,
    string? RegularLabel,
    bool IsSoloEntity,
    IReadOnlyList<LeagueStandingsMemberDto> ActiveMembers);

public sealed record SeasonStandingsResponseDto(
    Guid SeasonId,
    Guid LeagueId,
    int SeasonNumber,
    string SeasonName,
    SeasonStatus Status,
    CompetitionFormat CompetitionFormat,
    SeasonRulesDto Rules,
    bool RulesLocked,
    int CompletedCountedMatches,
    int KeptMatchesCount,
    int CompletedRegularWindowGames,
    bool RegularsEnabled,
    string RegularDisplayLabel,
    IReadOnlyList<SeasonStandingsEntryDto> Entries);

public sealed record SeasonDetailDto(
    SeasonSummaryDto Season,
    SeasonStandingsResponseDto Standings,
    IReadOnlyList<SeasonRosterEntryDto> Roster,
    IReadOnlyList<LeagueRecentMatchDto> Matches);

public sealed record CreateSeasonRequest(
    string? Name = null,
    SeasonRulesDto? Rules = null,
    DateTimeOffset? StartsAtUtc = null,
    DateTimeOffset? EndsAtUtc = null,
    int? TargetWeeks = null,
    bool BackfillExistingMatches = false);

public sealed record UpdateSeasonRulesRequest(
    SeasonRulesDto? Rules = null,
    string? Name = null,
    DateTimeOffset? StartsAtUtc = null,
    DateTimeOffset? EndsAtUtc = null,
    int? TargetWeeks = null);

public sealed record UpdateLeagueDefaultSeasonRulesRequest(
    SeasonRulesDto? DefaultSeasonRules = null);

public sealed record VoidLeagueMatchRequest(
    string? Reason = null);

public sealed record RegisterSeasonRosterRequest(
    Guid? TeamId = null);
