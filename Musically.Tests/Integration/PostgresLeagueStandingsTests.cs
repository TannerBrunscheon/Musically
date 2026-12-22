using Dapper;
using Microsoft.Extensions.Options;
using Musically.API.Auth;
using Musically.API.Contracts;
using Musically.API.Persistence.Leagues;
using Musically.API.Persistence.Leagues.Postgres;
using Musically.Tests.Infrastructure;
using Npgsql;

namespace Musically.Tests.Integration;

[Collection(nameof(PostgresPersistenceCollection))]
public sealed class PostgresLeagueStandingsTests(PostgresDatabaseFixture db)
{
    [Fact]
    public async Task GetStandings_AggregatesStandingsMatches_EnumeratesActiveMembers_AndEvaluatesRegularBadges()
    {
        if (db.DataSource is null)
        {
            return;
        }

        Guid ownerId = Guid.NewGuid();
        Guid aliceId = Guid.NewGuid();
        Guid bobId = Guid.NewGuid();
        string suffix = ownerId.ToString("N")[..6];
        string room1 = $"S1{suffix.ToUpperInvariant()}";
        string room2 = $"S2{suffix.ToUpperInvariant()}";

        await using (NpgsqlConnection conn = await db.DataSource.OpenConnectionAsync())
        {
            await conn.ExecuteAsync(
                """
                INSERT INTO users (user_id, logto_subject, display_name)
                VALUES
                    (@OwnerId, @OwnerSub, @OwnerName),
                    (@AliceId, @AliceSub, @AliceName),
                    (@BobId, @BobSub, @BobName);
                """,
                new
                {
                    OwnerId = ownerId, OwnerSub = $"so-{suffix}", OwnerName = $"Host_{suffix}",
                    AliceId = aliceId, AliceSub = $"sa-{suffix}", AliceName = $"Alice_{suffix}",
                    BobId = bobId, BobSub = $"sb-{suffix}", BobName = $"Bob_{suffix}"
                });
        }

        PostgresLeagueStore leagueStore = new(db.DataSource);
        LeagueDetailDto league = await leagueStore.CreateLeagueAsync(
            ownerId,
            "Regulars League",
            $"reg-{suffix}",
            LeagueSettingsDto.Default with
            {
                CompetitionFormat = CompetitionFormat.Teams,
                RegularsEnabled = true,
                RegularPercent = 50,
                RegularWindowSize = 10,
                RegularCountExhibitionGames = false,
                RegularDisplayLabel = "VIP"
            },
            new RoomOptionsDto());

        PostgresLeagueTeamStore teamStore = new(db.DataSource);
        LeagueTeamDto team = await teamStore.CreateTeamAsync(league.LeagueId, "Quizards", aliceId, $"QZ{suffix.ToUpperInvariant()[..4]}");
        await teamStore.AddMemberAsync(league.LeagueId, team.TeamId, bobId, LeagueTeamRole.Member, maxTeamSize: 4);

        await using (NpgsqlConnection conn = await db.DataSource.OpenConnectionAsync())
        {
            await conn.ExecuteAsync(
                """
                INSERT INTO rooms (room_code, host_user_id, host_name, host_token_hash, status, total_rounds, current_round_number, league_id, counts_toward_standings)
                VALUES
                    (@Room1, @OwnerId, 'TestHost', 'hash1', 5, 1, 1, @LeagueId, true),
                    (@Room2, @OwnerId, 'TestHost', 'hash2', 5, 1, 1, @LeagueId, false);
                """,
                new { Room1 = room1, Room2 = room2, OwnerId = ownerId, league.LeagueId });
        }

        PostgresLeagueStandingsStore standingsStore = new(db.DataSource);
        await standingsStore.PersistMatchResultsAsync(
        [
            // Counts toward standings: Alice & Bob play together and win
            new LeagueMatchResultFact(
                room1,
                league.LeagueId,
                CountsTowardStandings: true,
                CompetitionFormat.Teams,
                LeagueEntityType.Team,
                team.TeamId,
                "Quizards",
                1500,
                1,
                DateTimeOffset.UtcNow.AddDays(-1),
                [aliceId, bobId]),
            // Exhibition: should NOT affect points/wins
            new LeagueMatchResultFact(
                room2,
                league.LeagueId,
                CountsTowardStandings: false,
                CompetitionFormat.Teams,
                LeagueEntityType.Team,
                team.TeamId,
                "Quizards",
                9000,
                1,
                DateTimeOffset.UtcNow,
                [aliceId])
        ]);

        LeagueStandingsResponseDto standings = await standingsStore.GetStandingsAsync(league);

        Assert.Equal(1, standings.CompletedStandingsGames);
        Assert.Equal(1, standings.CompletedRegularWindowGames); // Exhibition excluded
        LeagueStandingsEntryDto entry = Assert.Single(standings.Entries);
        Assert.Equal(1, entry.Rank);
        Assert.Equal(1, entry.GamesPlayed);
        Assert.Equal(1, entry.Wins);
        Assert.Equal(1500, entry.TotalPoints);
        Assert.True(entry.IsRegular);
        Assert.Equal("VIP", entry.RegularLabel);
        Assert.Equal(2, entry.ActiveMembers.Count);
        Assert.All(entry.ActiveMembers, m =>
        {
            Assert.True(m.IsRegular);
            Assert.Equal("VIP", m.RegularLabel);
        });

        // Verify PlayerStats returns MatchWins / FirstPlaceFinishes from league_match_results
        UserSyncService userSync = new(db.DataSource, Options.Create(new AuthOptions()));
        PlayerStatsRecord aliceStats = await userSync.GetPlayerStatsAsync(aliceId);
        Assert.Equal(2, aliceStats.MatchWins);
        Assert.Equal(2, aliceStats.FirstPlaceFinishes);
        Assert.Equal(0, aliceStats.AvgPointsPerGuessedSong);
    }
}
