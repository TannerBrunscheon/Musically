using System.Security.Claims;
using Dapper;
using Microsoft.Extensions.Options;
using Musically.API.Auth;
using Musically.API.Contracts;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.Rooms.Postgres;
using Musically.Tests.Infrastructure;
using Npgsql;

namespace Musically.Tests;

[Collection(nameof(PostgresPersistenceCollection))]
public sealed class PostgresUserSyncTests(PostgresDatabaseFixture fixture) : IAsyncLifetime
{
    public Task InitializeAsync() =>
        fixture.DataSource is null
            ? Task.CompletedTask
            : TestMigrationRunner.TruncateAllTablesAsync(fixture.DataSource);

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task UserSyncService_EnforcesAtomicVerifiedBootstrapAdmin()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        IOptions<AuthOptions> options = Options.Create(new AuthOptions
        {
            BootstrapAdminEmail = "admin@musically.test"
        });

        UserSyncService unverifiedService = new(fixture.DataSource, options);
        ClaimsPrincipal unverifiedAdminCandidate = new(new ClaimsIdentity(
        [
            new Claim("sub", "logto-unverified"),
            new Claim("email", "admin@musically.test"),
            new Claim("email_verified", "false"),
            new Claim("name", "Spoofed")
        ],
        "oidc"));

        UserRecord unverified = await unverifiedService.UpsertUserFromPrincipalAsync(unverifiedAdminCandidate, CancellationToken.None);
        Assert.False(unverified.IsAdmin);

        UserSyncService verifiedServiceA = new(fixture.DataSource, options);
        UserSyncService verifiedServiceB = new(fixture.DataSource, options);

        ClaimsPrincipal realAdmin = PostgresDatabaseFixture.BuildOidcPrincipal("logto-real-admin", "Admin@Musically.test", "Tanner");
        ClaimsPrincipal secondUser = PostgresDatabaseFixture.BuildOidcPrincipal("logto-second-user", "player@musically.test", "Guest Pro");

        UserRecord[] results = await Task.WhenAll(
            verifiedServiceA.UpsertUserFromPrincipalAsync(realAdmin, CancellationToken.None),
            verifiedServiceB.UpsertUserFromPrincipalAsync(secondUser, CancellationToken.None));

        Assert.True(results[0].IsAdmin);
        Assert.False(results[1].IsAdmin);

        UserRecord? reloaded = await verifiedServiceA.GetUserByIdAsync(results[0].UserId, CancellationToken.None);
        Assert.NotNull(reloaded);
        Assert.True(reloaded.IsAdmin);
        Assert.Equal("admin@musically.test", reloaded.Email);
    }

    [Fact]
    public async Task UserSyncService_GetPlayerStatsAsync_AggregatesIndependentlyWithoutCartesianMultiplication()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        IOptions<AuthOptions> options = Options.Create(new AuthOptions());
        UserSyncService userSync = new(fixture.DataSource, options);

        UserRecord host = await userSync.UpsertUserFromPrincipalAsync(
            PostgresDatabaseFixture.BuildOidcPrincipal("stats-host-sub", "stats-host@musically.test", "Stats Host"),
            CancellationToken.None);
        UserRecord player = await userSync.UpsertUserFromPrincipalAsync(
            PostgresDatabaseFixture.BuildOidcPrincipal("stats-player-sub", "stats-player@musically.test", "Stats Player"),
            CancellationToken.None);

        PlayerStatsRecord emptyStats = await userSync.GetPlayerStatsAsync(player.UserId, CancellationToken.None);
        Assert.Equal(0, emptyStats.GamesPlayed);
        Assert.Equal(0, emptyStats.RoundsSolved);
        Assert.Equal(0L, emptyStats.TotalPoints);
        Assert.Equal(0, emptyStats.AverageSolveTimeMs);

        PostgresRoomCreationStore creation = new(fixture.DataSource);
        PostgresRoomMembershipStore membership = new(fixture.DataSource);
        CreateRoomResultDto room1 = await creation.CreateRoomAsync(host.UserId, "Stats Host", 5, "replica-stats", cancellationToken: CancellationToken.None);
        CreateRoomResultDto room2 = await creation.CreateRoomAsync(host.UserId, "Stats Host", 5, "replica-stats", cancellationToken: CancellationToken.None);

        string playerSid1 = Guid.NewGuid().ToString("D").ToLowerInvariant();
        string playerSid2 = Guid.NewGuid().ToString("D").ToLowerInvariant();
        string otherSid = Guid.NewGuid().ToString("D").ToLowerInvariant();

        await membership.JoinRoomAsPlayerAsync(room1.RoomCode, playerSid1, player.UserId, "Stats Player", CancellationToken.None);
        await membership.JoinRoomAsPlayerAsync(room2.RoomCode, playerSid2, player.UserId, "Stats Player", CancellationToken.None);
        await membership.JoinRoomAsPlayerAsync(room1.RoomCode, otherSid, host.UserId, "Host As Player", CancellationToken.None);

        await using NpgsqlConnection conn = await fixture.DataSource.OpenConnectionAsync();
        Guid trackId = await conn.ExecuteScalarAsync<Guid>(
            "INSERT INTO tracks (raw_title, clean_title, artist_name) VALUES ('Song A', 'Song A', 'Artist A') RETURNING track_id;");

        Guid round1Id = await conn.ExecuteScalarAsync<Guid>(
            "INSERT INTO rounds (room_code, round_number, track_id, reveal_seed) VALUES (@RoomCode, 1, @TrackId, 11) RETURNING round_id;",
            new { room1.RoomCode, TrackId = trackId });
        Guid round2Id = await conn.ExecuteScalarAsync<Guid>(
            "INSERT INTO rounds (room_code, round_number, track_id, reveal_seed) VALUES (@RoomCode, 2, @TrackId, 22) RETURNING round_id;",
            new { room1.RoomCode, TrackId = trackId });
        Guid round3Id = await conn.ExecuteScalarAsync<Guid>(
            "INSERT INTO rounds (room_code, round_number, track_id, reveal_seed) VALUES (@RoomCode, 1, @TrackId, 33) RETURNING round_id;",
            new { room2.RoomCode, TrackId = trackId });

        const string insertResultSql = """
            INSERT INTO round_results (
                round_id, room_code, round_number, track_id, player_session_id, user_id, points_awarded, solve_time_ms
            ) VALUES (
                @RoundId, @RoomCode, @RoundNumber, @TrackId, @SessionId, @UserId, @Points, @SolveTimeMs
            );
            """;

        await conn.ExecuteAsync(insertResultSql, new { RoundId = round1Id, room1.RoomCode, RoundNumber = 1, TrackId = trackId, SessionId = playerSid1, player.UserId, Points = 900, SolveTimeMs = 1200 });
        await conn.ExecuteAsync(insertResultSql, new { RoundId = round2Id, room1.RoomCode, RoundNumber = 2, TrackId = trackId, SessionId = playerSid1, player.UserId, Points = 800, SolveTimeMs = 2400 });
        await conn.ExecuteAsync(insertResultSql, new { RoundId = round3Id, room2.RoomCode, RoundNumber = 1, TrackId = trackId, SessionId = playerSid2, player.UserId, Points = 700, SolveTimeMs = 3000 });
        // Decoy row for another user must not be counted
        await conn.ExecuteAsync(insertResultSql, new { RoundId = round1Id, room1.RoomCode, RoundNumber = 1, TrackId = trackId, SessionId = otherSid, host.UserId, Points = 999, SolveTimeMs = 500 });

        PlayerStatsRecord stats = await userSync.GetPlayerStatsAsync(player.UserId, CancellationToken.None);
        Assert.Equal(2, stats.GamesPlayed);
        Assert.Equal(3, stats.RoundsSolved);
        Assert.Equal(2400L, stats.TotalPoints);
        Assert.Equal(2200, stats.AverageSolveTimeMs);

        // Zero-song abandoned Lobby or unstarted Buffering room must not increment career GamesPlayed.
        CreateRoomResultDto zeroSongRoom = await creation.CreateRoomAsync(host.UserId, "Stats Host", 3, "replica-stats", cancellationToken: CancellationToken.None);
        string zeroSongSid = Guid.NewGuid().ToString("D").ToLowerInvariant();
        await membership.JoinRoomAsPlayerAsync(zeroSongRoom.RoomCode, zeroSongSid, player.UserId, "Stats Player", CancellationToken.None);
        await conn.ExecuteAsync(
            "INSERT INTO rounds (room_code, round_number, track_id, reveal_seed) VALUES (@RoomCode, 1, @TrackId, 44);",
            new { zeroSongRoom.RoomCode, TrackId = trackId });

        PlayerStatsRecord afterZeroSong = await userSync.GetPlayerStatsAsync(player.UserId, CancellationToken.None);
        Assert.Equal(2, afterZeroSong.GamesPlayed);
    }

    [Fact]
    public async Task UserSyncService_UpdateDisplayNameAndClaimGuestHistory_ProtectsAlreadyClaimedRows()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        IOptions<AuthOptions> options = Options.Create(new AuthOptions());
        UserSyncService userSync = new(fixture.DataSource, options);

        UserRecord userA = await userSync.UpsertUserFromPrincipalAsync(
            PostgresDatabaseFixture.BuildOidcPrincipal("claim-user-a", "usera@musically.test", "User A"),
            CancellationToken.None);
        UserRecord userB = await userSync.UpsertUserFromPrincipalAsync(
            PostgresDatabaseFixture.BuildOidcPrincipal("claim-user-b", "userb@musically.test", "User B"),
            CancellationToken.None);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            userSync.UpdateDisplayNameAsync(userA.UserId, "   ", CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            userSync.UpdateDisplayNameAsync(userA.UserId, new string('x', 41), CancellationToken.None));

        UserRecord? updated = await userSync.UpdateDisplayNameAsync(userA.UserId, "  DJ Tanner  ", CancellationToken.None);
        Assert.NotNull(updated);
        Assert.Equal("DJ Tanner", updated.DisplayName);

        UserRecord? missing = await userSync.UpdateDisplayNameAsync(Guid.NewGuid(), "Nobody", CancellationToken.None);
        Assert.Null(missing);

        PostgresRoomCreationStore creation = new(fixture.DataSource);
        PostgresRoomMembershipStore membership = new(fixture.DataSource);
        CreateRoomResultDto room1 = await creation.CreateRoomAsync(userA.UserId, "DJ Tanner", 5, "replica-claim", cancellationToken: CancellationToken.None);
        CreateRoomResultDto room2 = await creation.CreateRoomAsync(userA.UserId, "DJ Tanner", 5, "replica-claim", cancellationToken: CancellationToken.None);

        string guestSidUpper = Guid.NewGuid().ToString("D").ToUpperInvariant();
        string guestSidLower = guestSidUpper.ToLowerInvariant();
        string otherUsersSid = Guid.NewGuid().ToString("D").ToLowerInvariant();

        await membership.JoinRoomAsPlayerAsync(room1.RoomCode, guestSidUpper, null, "Guest One", CancellationToken.None);
        await membership.JoinRoomAsPlayerAsync(room2.RoomCode, guestSidUpper, null, "Guest One", CancellationToken.None);
        await membership.JoinRoomAsPlayerAsync(room1.RoomCode, otherUsersSid, userB.UserId, "User B Guest", CancellationToken.None);

        await using NpgsqlConnection conn = await fixture.DataSource.OpenConnectionAsync();
        Guid trackId = await conn.ExecuteScalarAsync<Guid>(
            "INSERT INTO tracks (raw_title, clean_title, artist_name) VALUES ('Song B', 'Song B', 'Artist B') RETURNING track_id;");

        Guid round1Id = await conn.ExecuteScalarAsync<Guid>(
            "INSERT INTO rounds (room_code, round_number, track_id, reveal_seed) VALUES (@RoomCode, 1, @TrackId, 101) RETURNING round_id;",
            new { room1.RoomCode, TrackId = trackId });
        Guid round2Id = await conn.ExecuteScalarAsync<Guid>(
            "INSERT INTO rounds (room_code, round_number, track_id, reveal_seed) VALUES (@RoomCode, 2, @TrackId, 102) RETURNING round_id;",
            new { room1.RoomCode, TrackId = trackId });
        Guid round3Id = await conn.ExecuteScalarAsync<Guid>(
            "INSERT INTO rounds (room_code, round_number, track_id, reveal_seed) VALUES (@RoomCode, 1, @TrackId, 103) RETURNING round_id;",
            new { room2.RoomCode, TrackId = trackId });

        const string insertResultSql = """
            INSERT INTO round_results (
                round_id, room_code, round_number, track_id, player_session_id, user_id, points_awarded, solve_time_ms
            ) VALUES (
                @RoundId, @RoomCode, @RoundNumber, @TrackId, @SessionId, @UserId, @Points, @SolveTimeMs
            );
            """;

        await conn.ExecuteAsync(insertResultSql, new { RoundId = round1Id, room1.RoomCode, RoundNumber = 1, TrackId = trackId, SessionId = guestSidLower, UserId = (Guid?)null, Points = 850, SolveTimeMs = 1500 });
        await conn.ExecuteAsync(insertResultSql, new { RoundId = round2Id, room1.RoomCode, RoundNumber = 2, TrackId = trackId, SessionId = guestSidLower, UserId = (Guid?)null, Points = 750, SolveTimeMs = 2500 });
        await conn.ExecuteAsync(insertResultSql, new { RoundId = round3Id, room2.RoomCode, RoundNumber = 1, TrackId = trackId, SessionId = guestSidLower, UserId = (Guid?)null, Points = 650, SolveTimeMs = 3500 });
        await conn.ExecuteAsync(insertResultSql, new { RoundId = round1Id, room1.RoomCode, RoundNumber = 1, TrackId = trackId, SessionId = otherUsersSid, UserId = (Guid?)userB.UserId, Points = 920, SolveTimeMs = 900 });

        ClaimGuestResult claimed = await userSync.ClaimGuestHistoryAsync(userA.UserId, guestSidUpper, CancellationToken.None);
        Assert.Equal(2, claimed.ClaimedRooms);
        Assert.Equal(3, claimed.ClaimedRoundResults);

        // Idempotent repeat and cross-user protection: userB cannot claim userA's rows, and userA cannot steal userB's rows
        ClaimGuestResult repeatClaim = await userSync.ClaimGuestHistoryAsync(userA.UserId, guestSidLower, CancellationToken.None);
        Assert.Equal(0, repeatClaim.ClaimedRooms);
        Assert.Equal(0, repeatClaim.ClaimedRoundResults);

        ClaimGuestResult stealAttemptByB = await userSync.ClaimGuestHistoryAsync(userB.UserId, guestSidLower, CancellationToken.None);
        Assert.Equal(0, stealAttemptByB.ClaimedRooms);
        Assert.Equal(0, stealAttemptByB.ClaimedRoundResults);

        ClaimGuestResult stealAttemptByA = await userSync.ClaimGuestHistoryAsync(userA.UserId, otherUsersSid, CancellationToken.None);
        Assert.Equal(0, stealAttemptByA.ClaimedRooms);
        Assert.Equal(0, stealAttemptByA.ClaimedRoundResults);

        Guid? persistedOwnerForGuest = await conn.ExecuteScalarAsync<Guid?>(
            "SELECT user_id FROM room_players WHERE room_code = @RoomCode AND player_session_id = @Sid;",
            new { room1.RoomCode, Sid = guestSidLower });
        Guid? persistedOwnerForOther = await conn.ExecuteScalarAsync<Guid?>(
            "SELECT user_id FROM room_players WHERE room_code = @RoomCode AND player_session_id = @Sid;",
            new { room1.RoomCode, Sid = otherUsersSid });

        Assert.Equal(userA.UserId, persistedOwnerForGuest);
        Assert.Equal(userB.UserId, persistedOwnerForOther);
    }

    [Fact]
    public async Task Card018_EnforcesUniqueUsernamesPreservesCustomNameAndAdoptsGuestNameOnSignUp()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        UserSyncService userSync = new(fixture.DataSource, Options.Create(new AuthOptions()));

        UserRecord initial = await userSync.UpsertUserFromPrincipalAsync(
            PostgresDatabaseFixture.BuildOidcPrincipal("card018-user-1", "c18a@musically.test", "BeatMaker018"),
            CancellationToken.None);

        UserRecord? renamed = await userSync.UpdateDisplayNameAsync(initial.UserId, "CustomVinyl018", CancellationToken.None);
        Assert.NotNull(renamed);
        Assert.Equal("CustomVinyl018", renamed.DisplayName);

        // Subsequent OIDC logins must NOT overwrite custom Musically username.
        UserRecord relogged = await userSync.UpsertUserFromPrincipalAsync(
            PostgresDatabaseFixture.BuildOidcPrincipal("card018-user-1", "c18a@musically.test", "DifferentOidcName"),
            CancellationToken.None);
        Assert.Equal("CustomVinyl018", relogged.DisplayName);

        // New user with colliding name is safely disambiguated, and manual rename conflict throws typed exception.
        UserRecord secondUser = await userSync.UpsertUserFromPrincipalAsync(
            PostgresDatabaseFixture.BuildOidcPrincipal("card018-user-2", "c18b@musically.test", "customvinyl018"),
            CancellationToken.None);
        Assert.NotEqual("CustomVinyl018", secondUser.DisplayName, StringComparer.OrdinalIgnoreCase);

        await Assert.ThrowsAsync<UsernameAlreadyTakenException>(() =>
            userSync.UpdateDisplayNameAsync(secondUser.UserId, "customvinyl018", CancellationToken.None));

        // Room membership blocks both in-room duplicates (case-insensitive) and registered username squatting.
        PostgresRoomCreationStore creation = new(fixture.DataSource);
        PostgresRoomMembershipStore membership = new(fixture.DataSource);
        CreateRoomResultDto room = await creation.CreateRoomAsync(initial.UserId, renamed.DisplayName, 5, "replica-c18", cancellationToken: CancellationToken.None);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            membership.JoinRoomAsPlayerAsync(room.RoomCode, Guid.NewGuid().ToString("D"), null, "customvinyl018", CancellationToken.None));

        string guestSid = Guid.NewGuid().ToString("D").ToLowerInvariant();
        string guestName = await GuestUsernameGenerator.SuggestAvailableUsernameAsync(fixture.DataSource, room.RoomCode, CancellationToken.None);
        Assert.InRange(guestName.Length, 3, 40);

        await membership.JoinRoomAsPlayerAsync(room.RoomCode, guestSid, null, guestName, CancellationToken.None);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            membership.JoinRoomAsPlayerAsync(room.RoomCode, Guid.NewGuid().ToString("D"), null, guestName.ToUpperInvariant(), CancellationToken.None));

        // Fresh user signing up right after a guest game adopts the played guest username cleanly.
        UserRecord brandNewSignUp = await userSync.UpsertUserFromPrincipalAsync(
            PostgresDatabaseFixture.BuildOidcPrincipal("card018-fresh-guest", "fresh018@musically.test", "fresh018@musically.test"),
            CancellationToken.None);

        ClaimGuestResult claimResult = await userSync.ClaimGuestHistoryAsync(
            brandNewSignUp.UserId,
            guestSid,
            adoptGuestDisplayName: true,
            CancellationToken.None);

        Assert.Equal(1, claimResult.ClaimedRooms);
        Assert.Equal(guestName, claimResult.AdoptedDisplayName);

        UserRecord? reloadedSignUp = await userSync.GetUserByIdAsync(brandNewSignUp.UserId, CancellationToken.None);
        Assert.NotNull(reloadedSignUp);
        Assert.Equal(guestName, reloadedSignUp.DisplayName);

        // Existing user who hosted or renamed previously (0 prior room_players rows) MUST NOT overwrite their username even with adoptGuestDisplayName = true.
        string hostOnlyGuestSid = Guid.NewGuid().ToString("D").ToLowerInvariant();
        await membership.JoinRoomAsPlayerAsync(room.RoomCode, hostOnlyGuestSid, null, "VinylFoxTemp99", CancellationToken.None);

        ClaimGuestResult existingHostClaim = await userSync.ClaimGuestHistoryAsync(
            initial.UserId,
            hostOnlyGuestSid,
            adoptGuestDisplayName: true,
            CancellationToken.None);

        Assert.Equal(1, existingHostClaim.ClaimedRooms);
        Assert.Null(existingHostClaim.AdoptedDisplayName);
        UserRecord? reloadedHost = await userSync.GetUserByIdAsync(initial.UserId, CancellationToken.None);
        Assert.Equal("CustomVinyl018", reloadedHost!.DisplayName);
    }
}
