using System.Text.Json;
using System.Text.Json.Serialization;
using Dapper;
using Musically.API.Contracts;
using Musically.API.Game.Leagues;
using Npgsql;

namespace Musically.API.Persistence.Leagues.Postgres;

public sealed partial class PostgresSeasonStore(NpgsqlDataSource dataSource) : ISeasonStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public async Task<SeasonRulesDto> GetDefaultSeasonRulesAsync(
        Guid leagueId,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT default_season_rules_json::text
            FROM leagues
            WHERE league_id = @LeagueId;
            """;

        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
        string? json = await conn.ExecuteScalarAsync<string?>(
            new CommandDefinition(sql, new { LeagueId = leagueId }, cancellationToken: cancellationToken));

        return DeserializeRules(json);
    }

    public async Task<SeasonRulesDto> UpdateDefaultSeasonRulesAsync(
        Guid leagueId,
        SeasonRulesDto rules,
        CancellationToken cancellationToken = default)
    {
        SeasonRulesDto normalized = SeasonRulesNormalizer.Normalize(rules);
        string json = JsonSerializer.Serialize(normalized, JsonOptions);

        const string sql = """
            UPDATE leagues
            SET default_season_rules_json = @Json::jsonb,
                updated_at_utc = now()
            WHERE league_id = @LeagueId;
            """;

        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
        await conn.ExecuteAsync(
            new CommandDefinition(sql, new { LeagueId = leagueId, Json = json }, cancellationToken: cancellationToken));

        return normalized;
    }

    private static SeasonSummaryDto MapSummary(SeasonRow r, IReadOnlyList<SeasonChampionDto> champions) =>
        new(
            r.SeasonId,
            r.LeagueId,
            r.SeasonNumber,
            r.Name,
            (SeasonStatus)r.Status,
            DeserializeRules(r.RulesJson),
            r.RulesLockedAtUtc.HasValue,
            r.RulesLockedAtUtc.HasValue ? ToUtcOffset(r.RulesLockedAtUtc.Value) : null,
            r.StartsAtUtc.HasValue ? ToUtcOffset(r.StartsAtUtc.Value) : null,
            r.EndsAtUtc.HasValue ? ToUtcOffset(r.EndsAtUtc.Value) : null,
            r.TargetWeeks,
            ToUtcOffset(r.CreatedAtUtc),
            r.ActivatedAtUtc.HasValue ? ToUtcOffset(r.ActivatedAtUtc.Value) : null,
            r.ArchivedAtUtc.HasValue ? ToUtcOffset(r.ArchivedAtUtc.Value) : null,
            r.CountedMatches,
            r.RosterCount,
            champions);

    private static SeasonChampionDto MapChampion(ChampionRow r) =>
        new(
            r.SeasonId,
            r.LeagueId,
            r.SeasonNumber,
            r.SeasonName,
            (LeagueEntityType)r.EntityType,
            r.EntityId,
            r.EntityName,
            r.FinalPoints,
            ToUtcOffset(r.AwardedAtUtc),
            DeserializeGuidList(r.MembersJson));

    private static LeagueMatchResultFact MapMatchFact(Guid leagueId, MatchFactRow r) =>
        new(
            r.RoomCode,
            leagueId,
            r.CountsTowardStandings,
            (CompetitionFormat)r.CompetitionFormat,
            (LeagueEntityType)r.EntityType,
            r.EntityId,
            r.EntityName,
            r.FinalPoints,
            r.FinalRank,
            ToUtcOffset(r.PlayedAtUtc),
            DeserializeGuidList(r.ParticipantsJson),
            r.IsSoloEntity,
            r.SeasonId,
            r.IsVoided,
            r.VoidReason,
            r.VoidedAtUtc.HasValue ? ToUtcOffset(r.VoidedAtUtc.Value) : null);

    private static SeasonRulesDto DeserializeRules(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return SeasonRulesDto.Default;
        }

        try
        {
            return SeasonRulesNormalizer.Normalize(JsonSerializer.Deserialize<SeasonRulesDto>(json, JsonOptions));
        }
        catch (JsonException)
        {
            return SeasonRulesDto.Default;
        }
    }

    private static IReadOnlyList<SeasonRosterMemberDto> DeserializeMembers(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<SeasonRosterMemberDto[]>(json, JsonOptions) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static IReadOnlyList<Guid> DeserializeGuidList(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<Guid[]>(json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static DateTimeOffset ToUtcOffset(DateTime value) =>
        new(DateTime.SpecifyKind(value, DateTimeKind.Utc));

    private sealed class SeasonRow
    {
        public Guid SeasonId { get; set; }
        public Guid LeagueId { get; set; }
        public int SeasonNumber { get; set; }
        public string Name { get; set; } = string.Empty;
        public int Status { get; set; }
        public string? RulesJson { get; set; }
        public DateTime? RulesLockedAtUtc { get; set; }
        public DateTime? StartsAtUtc { get; set; }
        public DateTime? EndsAtUtc { get; set; }
        public int? TargetWeeks { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        public DateTime? ActivatedAtUtc { get; set; }
        public DateTime? ArchivedAtUtc { get; set; }
        public int CountedMatches { get; set; }
        public int RosterCount { get; set; }
    }

    private sealed class RosterRow
    {
        public Guid SeasonId { get; set; }
        public int EntityType { get; set; }
        public Guid EntityId { get; set; }
        public string EntityName { get; set; } = string.Empty;
        public bool IsSoloEntity { get; set; }
        public int Status { get; set; }
        public string? MembersJson { get; set; }
        public DateTime UpdatedAtUtc { get; set; }
    }

    private sealed class ChampionRow
    {
        public Guid SeasonId { get; set; }
        public Guid LeagueId { get; set; }
        public int SeasonNumber { get; set; }
        public string SeasonName { get; set; } = string.Empty;
        public int EntityType { get; set; }
        public Guid EntityId { get; set; }
        public string EntityName { get; set; } = string.Empty;
        public long FinalPoints { get; set; }
        public DateTime AwardedAtUtc { get; set; }
        public string? MembersJson { get; set; }
    }

    private sealed class ProfileTrophyRow
    {
        public Guid SeasonId { get; set; }
        public Guid LeagueId { get; set; }
        public string LeagueName { get; set; } = string.Empty;
        public string LeagueSlug { get; set; } = string.Empty;
        public int SeasonNumber { get; set; }
        public string SeasonName { get; set; } = string.Empty;
        public int EntityType { get; set; }
        public Guid EntityId { get; set; }
        public string EntityName { get; set; } = string.Empty;
        public long FinalPoints { get; set; }
        public DateTime AwardedAtUtc { get; set; }
    }

    private sealed class TeamSyncRow
    {
        public Guid TeamId { get; set; }
        public string Name { get; set; } = string.Empty;
        public bool IsSoloEntity { get; set; }
        public bool IsArchived { get; set; }
    }

    private sealed class TeamMemberSyncRow
    {
        public Guid UserId { get; set; }
        public string DisplayName { get; set; } = string.Empty;
        public int Role { get; set; }
        public DateTime JoinedAtUtc { get; set; }
    }

    private sealed class MatchFactRow
    {
        public string RoomCode { get; set; } = string.Empty;
        public int EntityType { get; set; }
        public Guid EntityId { get; set; }
        public bool CountsTowardStandings { get; set; }
        public int CompetitionFormat { get; set; }
        public string EntityName { get; set; } = string.Empty;
        public int FinalPoints { get; set; }
        public int FinalRank { get; set; }
        public DateTime PlayedAtUtc { get; set; }
        public string? ParticipantsJson { get; set; }
        public Guid? SeasonId { get; set; }
        public bool IsVoided { get; set; }
        public string? VoidReason { get; set; }
        public DateTime? VoidedAtUtc { get; set; }
        public bool IsSoloEntity { get; set; }
    }
}
