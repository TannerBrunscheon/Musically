using System.Text.Json;
using Dapper;
using Musically.API.Contracts;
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
                room_code, entity_type, entity_id, league_id, counts_toward_standings,
                competition_format, entity_name, final_points, final_rank, played_at_utc, participants_json
            )
            VALUES (
                @RoomCode, @EntityType, @EntityId, @LeagueId, @CountsTowardStandings,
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
                MAX(r.played_at_utc) AS PlayedAtUtc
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
            new DateTimeOffset(DateTime.SpecifyKind(r.PlayedAtUtc, DateTimeKind.Utc)))).ToArray();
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
    }
}
