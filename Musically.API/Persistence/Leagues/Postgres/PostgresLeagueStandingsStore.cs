using System.Text.Json;
using Dapper;
using Musically.API.Contracts;
using Musically.API.Game.Leagues;
using Npgsql;

namespace Musically.API.Persistence.Leagues.Postgres;

public sealed class PostgresLeagueStandingsStore(NpgsqlDataSource dataSource) : ILeagueStandingsStore
{
    public async Task PersistMatchResultsAsync(
        IReadOnlyList<LeagueMatchResultFact> facts,
        CancellationToken cancellationToken = default)
    {
        if (facts.Count == 0)
        {
            return;
        }

        const string sql = """
            INSERT INTO league_match_results (
                room_code, entity_type, entity_id, league_id, season_id, counts_toward_standings,
                competition_format, entity_name, final_points, final_rank, played_at_utc, participants_json
            )
            VALUES (
                @RoomCode, @EntityType, @EntityId, @LeagueId, @SeasonId, @CountsTowardStandings,
                @CompetitionFormat, @EntityName, @FinalPoints, @FinalRank, @PlayedAtUtc, @ParticipantsJson::jsonb
            )
            ON CONFLICT (room_code, entity_type, entity_id) DO NOTHING;
            """;

        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction tx = await conn.BeginTransactionAsync(cancellationToken);

        foreach (LeagueMatchResultFact fact in facts)
        {
            await conn.ExecuteAsync(
                new CommandDefinition(
                    sql,
                    new
                    {
                        fact.RoomCode,
                        EntityType = (int)fact.EntityType,
                        fact.EntityId,
                        fact.LeagueId,
                        fact.SeasonId,
                        fact.CountsTowardStandings,
                        CompetitionFormat = (int)fact.CompetitionFormat,
                        fact.EntityName,
                        fact.FinalPoints,
                        fact.FinalRank,
                        fact.PlayedAtUtc,
                        ParticipantsJson = JsonSerializer.Serialize(fact.ParticipantUserIds)
                    },
                    tx,
                    cancellationToken: cancellationToken));
        }

        await tx.CommitAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<LeagueRecentMatchDto>> ListRecentMatchesAsync(
        Guid leagueId,
        int limit = 20,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT
                r.room_code AS RoomCode,
                bool_or(r.counts_toward_standings) AS CountsTowardStandings,
                MIN(r.competition_format) AS CompetitionFormat,
                COUNT(*)::int AS EntryCount,
                (array_agg(r.entity_name ORDER BY r.final_rank ASC, r.final_points DESC))[1] AS WinnerName,
                MAX(r.final_points)::int AS WinnerPoints,
                MAX(r.played_at_utc) AS PlayedAtUtc,
                (array_agg(r.season_id ORDER BY r.played_at_utc DESC))[1] AS SeasonId,
                bool_or(r.is_voided) AS IsVoided,
                (array_agg(r.void_reason ORDER BY r.voided_at_utc DESC NULLS LAST))[1] AS VoidReason,
                MAX(r.voided_at_utc) AS VoidedAtUtc
            FROM league_match_results r
            WHERE r.league_id = @LeagueId
            GROUP BY r.room_code
            ORDER BY MAX(r.played_at_utc) DESC
            LIMIT @Limit;
            """;

        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
        IEnumerable<RecentMatchRow> rows = await conn.QueryAsync<RecentMatchRow>(
            new CommandDefinition(sql, new { LeagueId = leagueId, Limit = Math.Clamp(limit, 1, 100) }, cancellationToken: cancellationToken));

        return rows.Select(r => new LeagueRecentMatchDto(
            r.RoomCode,
            r.CountsTowardStandings,
            (CompetitionFormat)r.CompetitionFormat,
            r.EntryCount,
            r.WinnerName,
            r.WinnerPoints,
            new DateTimeOffset(DateTime.SpecifyKind(r.PlayedAtUtc, DateTimeKind.Utc)),
            r.SeasonId,
            r.IsVoided,
            r.VoidReason,
            r.VoidedAtUtc.HasValue ? new DateTimeOffset(DateTime.SpecifyKind(r.VoidedAtUtc.Value, DateTimeKind.Utc)) : null)).ToArray();
    }

    public async Task<LeagueStandingsResponseDto> GetStandingsAsync(
        LeagueDetailDto league,
        CancellationToken cancellationToken = default)
    {
        const string resultsSql = """
            SELECT
                room_code AS RoomCode,
                entity_type AS EntityType,
                entity_id AS EntityId,
                counts_toward_standings AS CountsTowardStandings,
                competition_format AS CompetitionFormat,
                entity_name AS EntityName,
                final_points AS FinalPoints,
                final_rank AS FinalRank,
                played_at_utc AS PlayedAtUtc,
                participants_json::text AS ParticipantsJson,
                season_id AS SeasonId,
                is_voided AS IsVoided,
                void_reason AS VoidReason,
                voided_at_utc AS VoidedAtUtc
            FROM league_match_results
            WHERE league_id = @LeagueId
            ORDER BY played_at_utc DESC;
            """;

        const string teamMetaSql = """
            SELECT
                team_id AS TeamId,
                is_solo_entity AS IsSoloEntity
            FROM league_teams
            WHERE league_id = @LeagueId;
            """;

        const string activeMembersSql = """
            SELECT
                tm.team_id AS TeamId,
                tm.user_id AS UserId,
                u.display_name AS DisplayName,
                tm.role AS Role
            FROM league_team_members tm
            INNER JOIN league_teams t ON t.team_id = tm.team_id
            INNER JOIN users u ON u.user_id = tm.user_id
            WHERE tm.league_id = @LeagueId
              AND t.is_archived = false
            ORDER BY tm.role ASC, u.display_name ASC;
            """;

        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
        IEnumerable<ResultRow> rows = await conn.QueryAsync<ResultRow>(
            new CommandDefinition(resultsSql, new { league.LeagueId }, cancellationToken: cancellationToken));

        Dictionary<Guid, bool> teamSoloMap = [];
        Dictionary<Guid, List<ActiveMemberRow>> activeMembersByTeam = [];
        if (league.Settings.CompetitionFormat == CompetitionFormat.Teams)
        {
            IEnumerable<TeamMetaRow> metaRows = await conn.QueryAsync<TeamMetaRow>(
                new CommandDefinition(teamMetaSql, new { league.LeagueId }, cancellationToken: cancellationToken));
            foreach (TeamMetaRow m in metaRows)
            {
                teamSoloMap[m.TeamId] = m.IsSoloEntity;
            }

            IEnumerable<ActiveMemberRow> memberRows = await conn.QueryAsync<ActiveMemberRow>(
                new CommandDefinition(activeMembersSql, new { league.LeagueId }, cancellationToken: cancellationToken));
            foreach (ActiveMemberRow m in memberRows)
            {
                if (!activeMembersByTeam.TryGetValue(m.TeamId, out List<ActiveMemberRow>? list))
                {
                    list = [];
                    activeMembersByTeam[m.TeamId] = list;
                }
                list.Add(m);
            }
        }

        LeagueMatchResultFact[] facts = rows.Select(r => new LeagueMatchResultFact(
            RoomCode: r.RoomCode,
            LeagueId: league.LeagueId,
            CountsTowardStandings: r.CountsTowardStandings,
            CompetitionFormat: (CompetitionFormat)r.CompetitionFormat,
            EntityType: (LeagueEntityType)r.EntityType,
            EntityId: r.EntityId,
            EntityName: r.EntityName,
            FinalPoints: r.FinalPoints,
            FinalRank: r.FinalRank,
            PlayedAtUtc: new DateTimeOffset(DateTime.SpecifyKind(r.PlayedAtUtc, DateTimeKind.Utc)),
            ParticipantUserIds: ParseParticipants(r.ParticipantsJson),
            IsSoloEntity: teamSoloMap.GetValueOrDefault(r.EntityId, false),
            SeasonId: r.SeasonId,
            IsVoided: r.IsVoided,
            VoidReason: r.VoidReason,
            VoidedAtUtc: r.VoidedAtUtc.HasValue ? new DateTimeOffset(DateTime.SpecifyKind(r.VoidedAtUtc.Value, DateTimeKind.Utc)) : null)).ToArray();

        return LeagueStandingsAggregator.Build(
            league,
            facts,
            activeMembersByTeam.ToDictionary(
                kvp => kvp.Key,
                kvp => (IReadOnlyList<LeagueStandingsMemberSource>)kvp.Value
                    .Select(m => new LeagueStandingsMemberSource(m.UserId, m.DisplayName, (LeagueTeamRole)m.Role))
                    .ToArray()));
    }

    private static IReadOnlyList<Guid> ParseParticipants(string? json)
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

    private sealed class RecentMatchRow
    {
        public string RoomCode { get; set; } = string.Empty;
        public bool CountsTowardStandings { get; set; }
        public int CompetitionFormat { get; set; }
        public int EntryCount { get; set; }
        public string? WinnerName { get; set; }
        public int WinnerPoints { get; set; }
        public DateTime PlayedAtUtc { get; set; }
        public Guid? SeasonId { get; set; }
        public bool IsVoided { get; set; }
        public string? VoidReason { get; set; }
        public DateTime? VoidedAtUtc { get; set; }
    }

    private sealed class ResultRow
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
    }

    private sealed class TeamMetaRow
    {
        public Guid TeamId { get; set; }
        public bool IsSoloEntity { get; set; }
    }

    private sealed class ActiveMemberRow
    {
        public Guid TeamId { get; set; }
        public Guid UserId { get; set; }
        public string DisplayName { get; set; } = string.Empty;
        public int Role { get; set; }
    }
}
