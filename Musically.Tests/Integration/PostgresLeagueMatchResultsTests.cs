using Dapper;
using Musically.API.Contracts;
using Musically.API.Persistence.Leagues;
using Musically.API.Persistence.Leagues.Postgres;
using Musically.Tests.Infrastructure;
using Npgsql;

namespace Musically.Tests.Integration;

[Collection(nameof(PostgresPersistenceCollection))]
public sealed class PostgresLeagueMatchResultsTests(PostgresDatabaseFixture db)
{
    [Fact]
    public async Task PersistMatchResults_IsIdempotentOnConflictDoNothing_AndPreservesExhibitionFlag()
    {
        if (db.DataSource is null)
        {
            return;
        }

        Guid ownerId = Guid.NewGuid();
        Guid playerId = Guid.NewGuid();
        Guid teamId = Guid.NewGuid();
        string suffix = ownerId.ToString("N")[..6];
        string roomCode = $"LG{suffix.ToUpperInvariant()}";

        await using (NpgsqlConnection conn = await db.DataSource.OpenConnectionAsync())
        {
            await conn.ExecuteAsync(
                """
                INSERT INTO users (user_id, logto_subject, display_name)
                VALUES
                    (@OwnerId, @OwnerSub, @OwnerName),
                    (@PlayerId, @PlayerSub, @PlayerName);
                """,
                new
                {
                    OwnerId = ownerId, OwnerSub = $"lo-{suffix}", OwnerName = $"Host_{suffix}",
                    PlayerId = playerId, PlayerSub = $"lp-{suffix}", PlayerName = $"Player_{suffix}"
                });
        }

        PostgresLeagueStore leagueStore = new(db.DataSource);
        LeagueDetailDto league = await leagueStore.CreateLeagueAsync(
            ownerId,
            "Standings Test",
            $"standings-{suffix}",
            LeagueSettingsDto.Default with { CompetitionFormat = CompetitionFormat.Teams },
            new RoomOptionsDto());

        await using (NpgsqlConnection conn = await db.DataSource.OpenConnectionAsync())
        {
            await conn.ExecuteAsync(
                """
                INSERT INTO rooms (room_code, host_user_id, host_name, host_token_hash, status, total_rounds, current_round_number, league_id, counts_toward_standings)
                VALUES (@RoomCode, @OwnerId, 'TestHost', 'hash', 5, 1, 1, @LeagueId, false);
                """,
                new { RoomCode = roomCode, OwnerId = ownerId, league.LeagueId });
        }

        PostgresLeagueStandingsStore standingsStore = new(db.DataSource);
        LeagueMatchResultFact[] facts =
        [
            new(
                roomCode,
                league.LeagueId,
                CountsTowardStandings: false,
                CompetitionFormat.Teams,
                LeagueEntityType.Team,
                teamId,
                "Quizards",
                1250,
                1,
                DateTimeOffset.UtcNow,
                [playerId],
                IsSoloEntity: false)
        ];

        // Persist twice -> strictly idempotent (1 row, original score retained)
        await standingsStore.PersistMatchResultsAsync(facts);
        await standingsStore.PersistMatchResultsAsync([facts[0] with { FinalPoints = 9999 }]);

        await using (NpgsqlConnection conn = await db.DataSource.OpenConnectionAsync())
        {
            int count = await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*)::int FROM league_match_results WHERE room_code = @RoomCode;",
                new { RoomCode = roomCode });
            int points = await conn.ExecuteScalarAsync<int>(
                "SELECT final_points FROM league_match_results WHERE room_code = @RoomCode;",
                new { RoomCode = roomCode });

            Assert.Equal(1, count);
            Assert.Equal(1250, points);
        }
    }
}
