using System.Text.Json;
using System.Text.Json.Serialization;
using Dapper;
using Musically.API.Contracts;
using Musically.API.Game.Leagues;
using Npgsql;

namespace Musically.API.Persistence.Leagues.Postgres;

public sealed partial class PostgresSeasonStore
{
    public async Task<IReadOnlyList<SeasonSummaryDto>> ListSeasonsAsync(
        Guid leagueId,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT
                s.season_id AS SeasonId,
                s.league_id AS LeagueId,
                s.season_number AS SeasonNumber,
                s.name AS Name,
                s.status AS Status,
                s.rules_json::text AS RulesJson,
                s.rules_locked_at_utc AS RulesLockedAtUtc,
                s.starts_at_utc AS StartsAtUtc,
                s.ends_at_utc AS EndsAtUtc,
                s.target_weeks AS TargetWeeks,
                s.created_at_utc AS CreatedAtUtc,
                s.activated_at_utc AS ActivatedAtUtc,
                s.archived_at_utc AS ArchivedAtUtc,
                COALESCE((
                    SELECT COUNT(DISTINCT m.room_code)::int
                    FROM league_match_results m
                    WHERE m.season_id = s.season_id
                      AND m.counts_toward_standings = true
                      AND m.is_voided = false
                ), 0) AS CountedMatches,
                COALESCE((
                    SELECT COUNT(*)::int
                    FROM season_rosters sr
                    WHERE sr.season_id = s.season_id
                      AND sr.status = 0
                ), 0) AS RosterCount
            FROM seasons s
            WHERE s.league_id = @LeagueId
            ORDER BY s.season_number DESC;
            """;

        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
        SeasonRow[] rows = (await conn.QueryAsync<SeasonRow>(
            new CommandDefinition(sql, new { LeagueId = leagueId }, cancellationToken: cancellationToken))).ToArray();

        if (rows.Length == 0)
        {
            return [];
        }

        Dictionary<Guid, List<SeasonChampionDto>> championsBySeason = await LoadChampionsBySeasonAsync(conn, leagueId, cancellationToken);
        return rows.Select(r => MapSummary(r, championsBySeason.GetValueOrDefault(r.SeasonId) ?? [])).ToArray();
    }

    public async Task<SeasonSummaryDto?> GetOpenSeasonAsync(
        Guid leagueId,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<SeasonSummaryDto> seasons = await ListSeasonsAsync(leagueId, cancellationToken);
        return seasons.FirstOrDefault(s => s.Status != SeasonStatus.Archived);
    }

    public async Task<SeasonDetailDto?> GetSeasonDetailAsync(
        LeagueDetailDto league,
        Guid seasonId,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<SeasonSummaryDto> all = await ListSeasonsAsync(league.LeagueId, cancellationToken);
        SeasonSummaryDto? summary = all.FirstOrDefault(s => s.SeasonId == seasonId);
        if (summary is null)
        {
            return null;
        }

        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
        SeasonRosterEntryDto[] roster = await LoadRosterAsync(conn, seasonId, cancellationToken);
        LeagueMatchResultFact[] seasonFacts = await LoadSeasonMatchFactsAsync(conn, league.LeagueId, seasonId, cancellationToken);
        LeagueMatchResultFact[] allLeagueFacts = await LoadAllLeagueMatchFactsAsync(conn, league.LeagueId, cancellationToken);

        LeagueRecentMatchDto[] matches = seasonFacts
            .GroupBy(f => f.RoomCode, StringComparer.OrdinalIgnoreCase)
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
                    seasonId,
                    g.Any(f => f.IsVoided),
                    g.FirstOrDefault(f => f.IsVoided)?.VoidReason,
                    g.Where(f => f.VoidedAtUtc.HasValue).Select(f => f.VoidedAtUtc).Max());
            })
            .OrderByDescending(m => m.PlayedAtUtc)
            .ToArray();

        Dictionary<Guid, IReadOnlyList<SeasonMemberInfo>> membersByTeam = roster
            .Where(r => r.EntityType == LeagueEntityType.Team && r.Status == SeasonRosterStatus.Active)
            .ToDictionary(
                r => r.EntityId,
                r => (IReadOnlyList<SeasonMemberInfo>)r.Members
                    .Select(m => new SeasonMemberInfo(m.UserId, m.DisplayName, m.Role))
                    .ToArray());

        (IReadOnlyList<string> windowRooms, Dictionary<Guid, int> userCounts, Dictionary<Guid, int> entityCounts) =
            BuildRegularWindowCounts(league.Settings, allLeagueFacts);

        SeasonStandingsResponseDto standings = SeasonStandingsCalculator.Calculate(
            summary.SeasonId,
            league.LeagueId,
            summary.SeasonNumber,
            summary.Name,
            summary.Status,
            league.Settings,
            summary.Rules,
            summary.RulesLocked,
            seasonFacts.Select(f => new SeasonMatchResultInput(
                f.RoomCode,
                f.CountsTowardStandings,
                f.IsVoided,
                f.EntityType,
                f.EntityId,
                f.EntityName,
                f.FinalPoints,
                f.FinalRank,
                f.PlayedAtUtc,
                f.ParticipantUserIds,
                f.IsSoloEntity)).ToArray(),
            membersByTeam,
            windowRooms,
            userCounts,
            entityCounts);

        return new SeasonDetailDto(summary, standings, roster, matches);
    }


    public async Task<IReadOnlyList<SeasonChampionDto>> ListDefendingChampionsAsync(
        Guid leagueId,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT
                c.season_id AS SeasonId,
                c.league_id AS LeagueId,
                s.season_number AS SeasonNumber,
                s.name AS SeasonName,
                c.entity_type AS EntityType,
                c.entity_id AS EntityId,
                c.entity_name AS EntityName,
                c.final_points AS FinalPoints,
                c.awarded_at_utc AS AwardedAtUtc,
                c.member_user_ids_json::text AS MembersJson
            FROM season_champions c
            INNER JOIN seasons s ON s.season_id = c.season_id
            WHERE c.league_id = @LeagueId
              AND s.season_number = (
                  SELECT MAX(s2.season_number)
                  FROM seasons s2
                  INNER JOIN season_champions c2 ON c2.season_id = s2.season_id
                  WHERE s2.league_id = @LeagueId
              )
            ORDER BY c.entity_name ASC;
            """;

        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
        IEnumerable<ChampionRow> rows = await conn.QueryAsync<ChampionRow>(
            new CommandDefinition(sql, new { LeagueId = leagueId }, cancellationToken: cancellationToken));

        return rows.Select(MapChampion).ToArray();
    }

    public async Task<IReadOnlyList<ProfileSeasonTrophyDto>> ListProfileTrophiesAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT
                c.season_id AS SeasonId,
                c.league_id AS LeagueId,
                l.name AS LeagueName,
                l.slug AS LeagueSlug,
                s.season_number AS SeasonNumber,
                s.name AS SeasonName,
                c.entity_type AS EntityType,
                c.entity_id AS EntityId,
                c.entity_name AS EntityName,
                c.final_points AS FinalPoints,
                c.awarded_at_utc AS AwardedAtUtc
            FROM season_champions c
            INNER JOIN seasons s ON s.season_id = c.season_id
            INNER JOIN leagues l ON l.league_id = c.league_id
            WHERE (c.entity_type = 0 AND c.entity_id = @UserId)
               OR (c.member_user_ids_json @> to_jsonb(ARRAY[@UserIdStr]))
            ORDER BY c.awarded_at_utc DESC;
            """;

        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
        IEnumerable<ProfileTrophyRow> rows = await conn.QueryAsync<ProfileTrophyRow>(
            new CommandDefinition(sql, new { UserId = userId, UserIdStr = userId.ToString() }, cancellationToken: cancellationToken));

        return rows.Select(r => new ProfileSeasonTrophyDto(
            r.SeasonId,
            r.LeagueId,
            r.LeagueName,
            r.LeagueSlug,
            r.SeasonNumber,
            r.SeasonName,
            (LeagueEntityType)r.EntityType,
            r.EntityId,
            r.EntityName,
            r.FinalPoints,
            ToUtcOffset(r.AwardedAtUtc))).ToArray();
    }


    private static async Task<Dictionary<Guid, List<SeasonChampionDto>>> LoadChampionsBySeasonAsync(
        NpgsqlConnection conn,
        Guid leagueId,
        CancellationToken ct)
    {
        IEnumerable<ChampionRow> rows = await conn.QueryAsync<ChampionRow>(
            new CommandDefinition(
                """
                SELECT
                    c.season_id AS SeasonId,
                    c.league_id AS LeagueId,
                    s.season_number AS SeasonNumber,
                    s.name AS SeasonName,
                    c.entity_type AS EntityType,
                    c.entity_id AS EntityId,
                    c.entity_name AS EntityName,
                    c.final_points AS FinalPoints,
                    c.awarded_at_utc AS AwardedAtUtc,
                    c.member_user_ids_json::text AS MembersJson
                FROM season_champions c
                INNER JOIN seasons s ON s.season_id = c.season_id
                WHERE c.league_id = @LeagueId
                ORDER BY c.entity_name ASC;
                """,
                new { LeagueId = leagueId },
                cancellationToken: ct));

        Dictionary<Guid, List<SeasonChampionDto>> map = [];
        foreach (ChampionRow r in rows)
        {
            if (!map.TryGetValue(r.SeasonId, out List<SeasonChampionDto>? list))
            {
                list = [];
                map[r.SeasonId] = list;
            }
            list.Add(MapChampion(r));
        }

        return map;
    }

    private static async Task<SeasonRosterEntryDto[]> LoadRosterAsync(
        NpgsqlConnection conn,
        Guid seasonId,
        CancellationToken ct,
        NpgsqlTransaction? tx = null)
    {
        IEnumerable<RosterRow> rows = await conn.QueryAsync<RosterRow>(
            new CommandDefinition(
                """
                SELECT
                    season_id AS SeasonId,
                    entity_type AS EntityType,
                    entity_id AS EntityId,
                    entity_name AS EntityName,
                    is_solo_entity AS IsSoloEntity,
                    status AS Status,
                    members_json::text AS MembersJson,
                    updated_at_utc AS UpdatedAtUtc
                FROM season_rosters
                WHERE season_id = @SeasonId
                ORDER BY status ASC, entity_name ASC;
                """,
                new { SeasonId = seasonId },
                tx,
                cancellationToken: ct));

        return rows.Select(r => new SeasonRosterEntryDto(
            r.SeasonId,
            (LeagueEntityType)r.EntityType,
            r.EntityId,
            r.EntityName,
            r.IsSoloEntity,
            (SeasonRosterStatus)r.Status,
            DeserializeMembers(r.MembersJson),
            ToUtcOffset(r.UpdatedAtUtc))).ToArray();
    }

    private static async Task<LeagueMatchResultFact[]> LoadSeasonMatchFactsAsync(
        NpgsqlConnection conn,
        Guid leagueId,
        Guid seasonId,
        CancellationToken ct,
        NpgsqlTransaction? tx = null)
    {
        const string sql = """
            SELECT
                r.room_code AS RoomCode,
                r.entity_type AS EntityType,
                r.entity_id AS EntityId,
                r.counts_toward_standings AS CountsTowardStandings,
                r.competition_format AS CompetitionFormat,
                r.entity_name AS EntityName,
                r.final_points AS FinalPoints,
                r.final_rank AS FinalRank,
                r.played_at_utc AS PlayedAtUtc,
                r.participants_json::text AS ParticipantsJson,
                r.season_id AS SeasonId,
                r.is_voided AS IsVoided,
                r.void_reason AS VoidReason,
                r.voided_at_utc AS VoidedAtUtc,
                COALESCE(t.is_solo_entity, false) AS IsSoloEntity
            FROM league_match_results r
            LEFT JOIN league_teams t ON r.entity_type = 1 AND t.team_id = r.entity_id
            WHERE r.league_id = @LeagueId AND r.season_id = @SeasonId
            ORDER BY r.played_at_utc DESC;
            """;

        IEnumerable<MatchFactRow> rows = await conn.QueryAsync<MatchFactRow>(
            new CommandDefinition(sql, new { LeagueId = leagueId, SeasonId = seasonId }, tx, cancellationToken: ct));

        return rows.Select(r => MapMatchFact(leagueId, r)).ToArray();
    }

    private static async Task<LeagueMatchResultFact[]> LoadAllLeagueMatchFactsAsync(
        NpgsqlConnection conn,
        Guid leagueId,
        CancellationToken ct)
    {
        const string sql = """
            SELECT
                r.room_code AS RoomCode,
                r.entity_type AS EntityType,
                r.entity_id AS EntityId,
                r.counts_toward_standings AS CountsTowardStandings,
                r.competition_format AS CompetitionFormat,
                r.entity_name AS EntityName,
                r.final_points AS FinalPoints,
                r.final_rank AS FinalRank,
                r.played_at_utc AS PlayedAtUtc,
                r.participants_json::text AS ParticipantsJson,
                r.season_id AS SeasonId,
                r.is_voided AS IsVoided,
                r.void_reason AS VoidReason,
                r.voided_at_utc AS VoidedAtUtc,
                false AS IsSoloEntity
            FROM league_match_results r
            WHERE r.league_id = @LeagueId AND r.is_voided = false
            ORDER BY r.played_at_utc DESC;
            """;

        IEnumerable<MatchFactRow> rows = await conn.QueryAsync<MatchFactRow>(
            new CommandDefinition(sql, new { LeagueId = leagueId }, cancellationToken: ct));

        return rows.Select(r => MapMatchFact(leagueId, r)).ToArray();
    }

    private static (IReadOnlyList<string> WindowRooms, Dictionary<Guid, int> UserCounts, Dictionary<Guid, int> EntityCounts)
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

}
