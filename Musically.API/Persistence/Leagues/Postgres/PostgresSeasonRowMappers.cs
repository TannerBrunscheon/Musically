using System.Text.Json;
using System.Text.Json.Serialization;
using Dapper;
using Musically.API.Contracts;
using Musically.API.Game.Leagues;
using Npgsql;

namespace Musically.API.Persistence.Leagues.Postgres;

internal static class PostgresSeasonRowMappers
{
    internal static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    internal static (IReadOnlyList<string> WindowRooms, Dictionary<Guid, int> UserCounts, Dictionary<Guid, int> EntityCounts)
        BuildRegularWindowCounts(LeagueSettingsDto settings, IReadOnlyList<LeagueMatchResultFact> allNonVoidedFacts)
    {
        LeagueEntityType targetType = settings.CompetitionFormat == CompetitionFormat.Teams
            ? LeagueEntityType.Team
            : LeagueEntityType.Player;
        LeagueMatchResultFact[] relevant = allNonVoidedFacts
            .Where(f => f.EntityType == targetType && !f.IsVoided)
            .ToArray();

        IReadOnlyList<string> windowRooms = RegularBadgeEvaluator.SelectWindowRoomCodes(
            relevant.Select(f => (f.RoomCode, f.CountsTowardStandings, f.PlayedAtUtc)),
            settings);
        HashSet<string> windowSet = new(windowRooms, StringComparer.OrdinalIgnoreCase);

        Dictionary<Guid, HashSet<string>> userRooms = [];
        Dictionary<Guid, HashSet<string>> entityRooms = [];
        foreach (LeagueMatchResultFact fact in relevant)
        {
            if (!windowSet.Contains(fact.RoomCode))
            {
                continue;
            }

            if (!entityRooms.TryGetValue(fact.EntityId, out HashSet<string>? eSet))
            {
                eSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                entityRooms[fact.EntityId] = eSet;
            }
            eSet.Add(fact.RoomCode);

            if (fact.EntityType == LeagueEntityType.Player && fact.EntityId != Guid.Empty)
            {
                if (!userRooms.TryGetValue(fact.EntityId, out HashSet<string>? uSet))
                {
                    uSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    userRooms[fact.EntityId] = uSet;
                }
                uSet.Add(fact.RoomCode);
            }

            foreach (Guid uid in fact.ParticipantUserIds)
            {
                if (uid == Guid.Empty) continue;
                if (!userRooms.TryGetValue(uid, out HashSet<string>? uSet))
                {
                    uSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    userRooms[uid] = uSet;
                }
                uSet.Add(fact.RoomCode);
            }
        }

        return (
            windowRooms,
            userRooms.ToDictionary(k => k.Key, v => v.Value.Count),
            entityRooms.ToDictionary(k => k.Key, v => v.Value.Count));
    }


    internal static SeasonSummaryDto MapSummary(SeasonRow r, IReadOnlyList<SeasonChampionDto> champions) =>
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

    internal static SeasonChampionDto MapChampion(ChampionRow r) =>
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

    internal static LeagueMatchResultFact MapMatchFact(Guid leagueId, MatchFactRow r) =>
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

    internal static SeasonRulesDto DeserializeRules(string? json)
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

    internal static IReadOnlyList<SeasonRosterMemberDto> DeserializeMembers(string? json)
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

    internal static IReadOnlyList<Guid> DeserializeGuidList(string? json)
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

    internal static DateTimeOffset ToUtcOffset(DateTime value) =>
        new(DateTime.SpecifyKind(value, DateTimeKind.Utc));

    internal sealed class SeasonRow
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

    internal sealed class RosterRow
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

    internal sealed class ChampionRow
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

    internal sealed class ProfileTrophyRow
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

    internal sealed class TeamSyncRow
    {
        public Guid TeamId { get; set; }
        public string Name { get; set; } = string.Empty;
        public bool IsSoloEntity { get; set; }
        public bool IsArchived { get; set; }
    }

    internal sealed class TeamMemberSyncRow
    {
        public Guid UserId { get; set; }
        public string DisplayName { get; set; } = string.Empty;
        public int Role { get; set; }
        public DateTime JoinedAtUtc { get; set; }
    }

    internal sealed class MatchFactRow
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
