using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Security.Claims;
using System.Xml.Linq;
using Dapper;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Musically.API.Auth;
using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Hubs;
using Npgsql;
using OpenTelemetry;
using OpenTelemetry.Trace;
using PostgreSignalR;

namespace Musically.Tests;

public sealed class PostgresDatabaseFixture : IAsyncLifetime
{
    public NpgsqlDataSource? DataSource { get; private set; }

    public async Task InitializeAsync()
    {
        string? connectionString = Environment.GetEnvironmentVariable("MUSICALLY_TEST_DB");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        DataSource = new NpgsqlDataSourceBuilder(connectionString).Build();

        string repoRoot = ResolveRepoRoot();
        string v1Sql = await File.ReadAllTextAsync(Path.Combine(repoRoot, "Musically.Database", "migrations", "V1__bootstrap.sql"));
        string v2Sql = await File.ReadAllTextAsync(Path.Combine(repoRoot, "Musically.Database", "migrations", "V2__core_game_tables.sql"));
        string v3Sql = await File.ReadAllTextAsync(Path.Combine(repoRoot, "Musically.Database", "migrations", "V3__room_music_source.sql"));
        string v4Sql = await File.ReadAllTextAsync(Path.Combine(repoRoot, "Musically.Database", "migrations", "V4__sixty_second_rounds_and_dual_solve.sql"));
        string v5Sql = await File.ReadAllTextAsync(Path.Combine(repoRoot, "Musically.Database", "migrations", "V5__unique_usernames.sql"));
        string v6Sql = await File.ReadAllTextAsync(Path.Combine(repoRoot, "Musically.Database", "migrations", "V6__rounds_and_songs_hierarchy.sql"));
        string v7Sql = await File.ReadAllTextAsync(Path.Combine(repoRoot, "Musically.Database", "migrations", "V7__stage_display_token.sql"));
        string v8Sql = await File.ReadAllTextAsync(Path.Combine(repoRoot, "Musically.Database", "migrations", "V8__round_queued_tracks.sql"));
        string v9Sql = await File.ReadAllTextAsync(Path.Combine(repoRoot, "Musically.Database", "migrations", "V9__room_moderation_and_blocklist.sql"));
        string v10Sql = await File.ReadAllTextAsync(Path.Combine(repoRoot, "Musically.Database", "migrations", "V10__room_options_and_reveal_speed.sql"));

        await using NpgsqlConnection conn = await DataSource.OpenConnectionAsync();
        bool alreadyMigrated = await TableExistsAsync(conn, "room_players");
        if (!alreadyMigrated)
        {
            try
            {
                await using NpgsqlCommand v1Cmd = new(v1Sql, conn);
                await v1Cmd.ExecuteNonQueryAsync();
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                // Another parallel test fixture initialized pgcrypto concurrently.
            }

            await using (NpgsqlCommand v2Cmd = new(v2Sql, conn))
            {
                await v2Cmd.ExecuteNonQueryAsync();
            }
        }

        await using (NpgsqlCommand v3Cmd = new(v3Sql, conn))
        {
            await v3Cmd.ExecuteNonQueryAsync();
        }

        await using (NpgsqlCommand v4Cmd = new(v4Sql, conn))
        {
            await v4Cmd.ExecuteNonQueryAsync();
        }

        await using (NpgsqlCommand v5Cmd = new(v5Sql, conn))
        {
            await v5Cmd.ExecuteNonQueryAsync();
        }

        await using (NpgsqlCommand v6Cmd = new(v6Sql, conn))
        {
            await v6Cmd.ExecuteNonQueryAsync();
        }

        await using (NpgsqlCommand v7Cmd = new(v7Sql, conn))
        {
            await v7Cmd.ExecuteNonQueryAsync();
        }

        await using (NpgsqlCommand v8Cmd = new(v8Sql, conn))
        {
            await v8Cmd.ExecuteNonQueryAsync();
        }

        await using (NpgsqlCommand v9Cmd = new(v9Sql, conn))
        {
            await v9Cmd.ExecuteNonQueryAsync();
        }

        await using (NpgsqlCommand v10Cmd = new(v10Sql, conn))
        {
            await v10Cmd.ExecuteNonQueryAsync();
        }
    }

    public async Task DisposeAsync()
    {
        if (DataSource is not null)
        {
            await DataSource.DisposeAsync();
        }
    }

    private static async Task<bool> TableExistsAsync(NpgsqlConnection conn, string tableName)
    {
        const string sql = """
            SELECT EXISTS (
                SELECT 1
                FROM information_schema.tables
                WHERE table_schema = 'public' AND table_name = @TableName
            );
            """;
        await using NpgsqlCommand cmd = new(sql, conn);
        cmd.Parameters.AddWithValue("TableName", tableName);
        object? result = await cmd.ExecuteScalarAsync();
        return result is true;
    }

    private static string ResolveRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Musically.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new DirectoryNotFoundException("Could not locate Musically.sln root.");
    }
}

/// <summary>
/// Real PostgreSQL persistence & concurrency tests executed against Postgres 17
/// whenever MUSICALLY_TEST_DB is configured (CI and Docker verification runs).
/// </summary>
public sealed class PostgresPersistenceTests(PostgresDatabaseFixture fixture)
    : IClassFixture<PostgresDatabaseFixture>, IAsyncLifetime
{
    public async Task InitializeAsync()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        await using NpgsqlConnection conn = await fixture.DataSource.OpenConnectionAsync();
        await using NpgsqlCommand truncateCmd = new(
            "TRUNCATE TABLE round_results, room_players, rounds, rooms, user_music_connections, tracks, data_protection_keys, users CASCADE;",
            conn);
        await truncateCmd.ExecuteNonQueryAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task DataProtectionXmlRepository_RoundTripsKeysInPostgres()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        PostgresXmlRepository repoA = new(fixture.DataSource, NullLogger<PostgresXmlRepository>.Instance);
        XElement keyXml = new("key", new XAttribute("id", Guid.NewGuid()), new XElement("secret", "abc"));
        repoA.StoreElement(keyXml, "key-test-1");

        PostgresXmlRepository repoB = new(fixture.DataSource, NullLogger<PostgresXmlRepository>.Instance);
        IReadOnlyCollection<XElement> loaded = repoB.GetAllElements();

        Assert.Contains(loaded, el => (string?)el.Attribute("id") == (string?)keyXml.Attribute("id"));

        // Verify full IDataProtectionProvider key persistence across two isolated ServiceProviders
        ServiceCollection servicesA = new();
        servicesA.AddLogging();
        servicesA.AddSingleton(fixture.DataSource);
        servicesA.AddDataProtection().SetApplicationName("MusicallyTest").PersistKeysToPostgres(servicesA);
        await using ServiceProvider spA = servicesA.BuildServiceProvider();
        IDataProtector protectorA = spA.GetRequiredService<IDataProtectionProvider>().CreateProtector("CookieAuth");
        string protectedPayload = protectorA.Protect("session-secret-payload");

        ServiceCollection servicesB = new();
        servicesB.AddLogging();
        servicesB.AddSingleton(fixture.DataSource);
        servicesB.AddDataProtection().SetApplicationName("MusicallyTest").PersistKeysToPostgres(servicesB);
        await using ServiceProvider spB = servicesB.BuildServiceProvider();
        IDataProtector protectorB = spB.GetRequiredService<IDataProtectionProvider>().CreateProtector("CookieAuth");
        Assert.Equal("session-secret-payload", protectorB.Unprotect(protectedPayload));
    }

    [Fact]
    public async Task PostgresBackplane_InitializesPayloadTableOnSharedDataSource()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Services.AddSingleton<NpgsqlDataSource>(_ => fixture.DataSource);
        builder.Services
            .AddSignalR()
            .AddPostgresBackplane(fixture.DataSource, options =>
            {
                options.Prefix = "musictrivia";
                options.ChannelRouting = ChannelRouting.Shared;
            })
            .AddBackplaneTablePayloadStrategy(options =>
            {
                options.AutomaticCleanup = true;
                options.AutomaticCleanupTtlMs = 5000;
                options.AutomaticCleanupIntervalMs = 60000;
            });

        await using WebApplication app = builder.Build();
        await app.InitializePostgresBackplanePayloadTableAsync();

        await using NpgsqlConnection conn = await fixture.DataSource.OpenConnectionAsync();
        await using NpgsqlCommand existsCmd = new(
            "SELECT EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = 'public' AND table_name = 'backplane_payloads');",
            conn);
        Assert.Equal(true, await existsCmd.ExecuteScalarAsync());
    }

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

        ClaimsPrincipal realAdmin = new(new ClaimsIdentity(
        [
            new Claim("sub", "logto-real-admin"),
            new Claim("email", "Admin@Musically.test"),
            new Claim("email_verified", "true"),
            new Claim("name", "Tanner")
        ],
        "oidc"));

        ClaimsPrincipal secondUser = new(new ClaimsIdentity(
        [
            new Claim("sub", "logto-second-user"),
            new Claim("email", "player@musically.test"),
            new Claim("email_verified", "true"),
            new Claim("name", "Guest Pro")
        ],
        "oidc"));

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
    public async Task PostgresRoomDirectory_HandlesRoomLifecycleTokenRotationAndRosterPrivacy()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        IOptions<AuthOptions> options = Options.Create(new AuthOptions());
        UserSyncService userSync = new(fixture.DataSource, options);
        UserRecord host = await userSync.UpsertUserFromPrincipalAsync(
            new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim("sub", "host-subject-pg"),
                new Claim("email", "host@musically.test"),
                new Claim("email_verified", "true"),
                new Claim("name", "Host PG")
            ],
            "oidc")),
            CancellationToken.None);

        PostgresRoomDirectoryService directory = new(fixture.DataSource);

        CreateRoomResultDto created = await directory.CreateRoomAsync(
            host.UserId,
            "Host PG",
            12,
            "replica-pg-1",
            CancellationToken.None);

        RoomSyncSnapshotDto hostSnap = await directory.JoinRoomAsHostAsync(
            created.RoomCode,
            created.HostToken,
            host.UserId,
            CancellationToken.None);
        Assert.Equal(created.RoomCode, hostSnap.RoomCode);
        Assert.Equal(12, hostSnap.TotalRounds);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            directory.JoinRoomAsHostAsync(created.RoomCode, "wrong-token", host.UserId, CancellationToken.None));

        (CreateRoomResultDto rotated, RoomSyncSnapshotDto recoveredSnap) =
            await directory.RecoverHostTokenAsync(created.RoomCode, host.UserId, CancellationToken.None);
        Assert.NotEqual(created.HostToken, rotated.HostToken);
        Assert.Equal(created.RoomCode, recoveredSnap.RoomCode);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            directory.JoinRoomAsHostAsync(created.RoomCode, created.HostToken, host.UserId, CancellationToken.None));

        string guestSessionId = Guid.NewGuid().ToString("D").ToUpperInvariant();
        PlayerJoinResult guestJoin = await directory.JoinRoomAsPlayerAsync(
            created.RoomCode,
            guestSessionId,
            null,
            "Zed Guest",
            CancellationToken.None);

        // Reconnecting with lowercase UUIDv4 updates the same player row instead of duplicating
        await directory.JoinRoomAsPlayerAsync(
            created.RoomCode,
            guestSessionId.ToLowerInvariant(),
            null,
            "Zed Guest",
            CancellationToken.None);

        string registeredSessionId = Guid.NewGuid().ToString("D");
        PlayerJoinResult regJoin = await directory.JoinRoomAsPlayerAsync(
            created.RoomCode,
            registeredSessionId,
            host.UserId,
            "Alice Pro",
            CancellationToken.None);

        Assert.Equal(2, regJoin.ActivePlayerCount);
        Assert.Equal(2, regJoin.TopPlayers.Count);
        Assert.Equal("Alice Pro", regJoin.TopPlayers[0].DisplayName);
        Assert.True(regJoin.TopPlayers[0].IsRegistered);
        Assert.Equal("Zed Guest", regJoin.TopPlayers[1].DisplayName);
        Assert.False(regJoin.TopPlayers[1].IsRegistered);
        Assert.DoesNotContain(regJoin.TopPlayers, p =>
            p.PlayerId == Guid.Parse(guestSessionId) || p.PlayerId == Guid.Parse(registeredSessionId));
        Assert.Equal(guestJoin.TopPlayers[0].PlayerId, regJoin.TopPlayers[1].PlayerId);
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
            BuildOidcPrincipal("stats-host-sub", "stats-host@musically.test", "Stats Host"),
            CancellationToken.None);
        UserRecord player = await userSync.UpsertUserFromPrincipalAsync(
            BuildOidcPrincipal("stats-player-sub", "stats-player@musically.test", "Stats Player"),
            CancellationToken.None);

        PlayerStatsRecord emptyStats = await userSync.GetPlayerStatsAsync(player.UserId, CancellationToken.None);
        Assert.Equal(0, emptyStats.GamesPlayed);
        Assert.Equal(0, emptyStats.RoundsSolved);
        Assert.Equal(0L, emptyStats.TotalPoints);
        Assert.Equal(0, emptyStats.AverageSolveTimeMs);

        PostgresRoomDirectoryService directory = new(fixture.DataSource);
        CreateRoomResultDto room1 = await directory.CreateRoomAsync(host.UserId, "Stats Host", 5, "replica-stats", CancellationToken.None);
        CreateRoomResultDto room2 = await directory.CreateRoomAsync(host.UserId, "Stats Host", 5, "replica-stats", CancellationToken.None);

        string playerSid1 = Guid.NewGuid().ToString("D").ToLowerInvariant();
        string playerSid2 = Guid.NewGuid().ToString("D").ToLowerInvariant();
        string otherSid = Guid.NewGuid().ToString("D").ToLowerInvariant();

        await directory.JoinRoomAsPlayerAsync(room1.RoomCode, playerSid1, player.UserId, "Stats Player", CancellationToken.None);
        await directory.JoinRoomAsPlayerAsync(room2.RoomCode, playerSid2, player.UserId, "Stats Player", CancellationToken.None);
        await directory.JoinRoomAsPlayerAsync(room1.RoomCode, otherSid, host.UserId, "Host As Player", CancellationToken.None);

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
            BuildOidcPrincipal("claim-user-a", "usera@musically.test", "User A"),
            CancellationToken.None);
        UserRecord userB = await userSync.UpsertUserFromPrincipalAsync(
            BuildOidcPrincipal("claim-user-b", "userb@musically.test", "User B"),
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

        PostgresRoomDirectoryService directory = new(fixture.DataSource);
        CreateRoomResultDto room1 = await directory.CreateRoomAsync(userA.UserId, "DJ Tanner", 5, "replica-claim", CancellationToken.None);
        CreateRoomResultDto room2 = await directory.CreateRoomAsync(userA.UserId, "DJ Tanner", 5, "replica-claim", CancellationToken.None);

        string guestSidUpper = Guid.NewGuid().ToString("D").ToUpperInvariant();
        string guestSidLower = guestSidUpper.ToLowerInvariant();
        string otherUsersSid = Guid.NewGuid().ToString("D").ToLowerInvariant();

        await directory.JoinRoomAsPlayerAsync(room1.RoomCode, guestSidUpper, null, "Guest One", CancellationToken.None);
        await directory.JoinRoomAsPlayerAsync(room2.RoomCode, guestSidUpper, null, "Guest One", CancellationToken.None);
        await directory.JoinRoomAsPlayerAsync(room1.RoomCode, otherUsersSid, userB.UserId, "User B Guest", CancellationToken.None);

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
            BuildOidcPrincipal("card018-user-1", "c18a@musically.test", "BeatMaker018"),
            CancellationToken.None);

        UserRecord? renamed = await userSync.UpdateDisplayNameAsync(initial.UserId, "CustomVinyl018", CancellationToken.None);
        Assert.NotNull(renamed);
        Assert.Equal("CustomVinyl018", renamed.DisplayName);

        // Subsequent OIDC logins must NOT overwrite custom Musically username.
        UserRecord relogged = await userSync.UpsertUserFromPrincipalAsync(
            BuildOidcPrincipal("card018-user-1", "c18a@musically.test", "DifferentOidcName"),
            CancellationToken.None);
        Assert.Equal("CustomVinyl018", relogged.DisplayName);

        // New user with colliding name is safely disambiguated, and manual rename conflict throws typed exception.
        UserRecord secondUser = await userSync.UpsertUserFromPrincipalAsync(
            BuildOidcPrincipal("card018-user-2", "c18b@musically.test", "customvinyl018"),
            CancellationToken.None);
        Assert.NotEqual("CustomVinyl018", secondUser.DisplayName, StringComparer.OrdinalIgnoreCase);

        await Assert.ThrowsAsync<UsernameAlreadyTakenException>(() =>
            userSync.UpdateDisplayNameAsync(secondUser.UserId, "customvinyl018", CancellationToken.None));

        // Room directory blocks both in-room duplicates (case-insensitive) and registered username squatting.
        PostgresRoomDirectoryService directory = new(fixture.DataSource);
        CreateRoomResultDto room = await directory.CreateRoomAsync(initial.UserId, renamed.DisplayName, 5, "replica-c18", CancellationToken.None);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            directory.JoinRoomAsPlayerAsync(room.RoomCode, Guid.NewGuid().ToString("D"), null, "customvinyl018", CancellationToken.None));

        string guestSid = Guid.NewGuid().ToString("D").ToLowerInvariant();
        string guestName = await GuestUsernameGenerator.SuggestAvailableUsernameAsync(fixture.DataSource, room.RoomCode, CancellationToken.None);
        Assert.InRange(guestName.Length, 3, 40);

        await directory.JoinRoomAsPlayerAsync(room.RoomCode, guestSid, null, guestName, CancellationToken.None);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            directory.JoinRoomAsPlayerAsync(room.RoomCode, Guid.NewGuid().ToString("D"), null, guestName.ToUpperInvariant(), CancellationToken.None));

        // Fresh user signing up right after a guest game adopts the played guest username cleanly.
        UserRecord brandNewSignUp = await userSync.UpsertUserFromPrincipalAsync(
            BuildOidcPrincipal("card018-fresh-guest", "fresh018@musically.test", "fresh018@musically.test"),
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
        await directory.JoinRoomAsPlayerAsync(room.RoomCode, hostOnlyGuestSid, null, "VinylFoxTemp99", CancellationToken.None);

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

    [Fact]
    public async Task PostgresRoomDirectory_PaginatesFullPlayerRosterBeyondTop15Cap()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        UserSyncService userSync = new(fixture.DataSource, Options.Create(new AuthOptions()));
        UserRecord host = await userSync.UpsertUserFromPrincipalAsync(
            BuildOidcPrincipal("card014-host", "c14host@musically.test", "Card14 Host"),
            CancellationToken.None);

        PostgresRoomDirectoryService directory = new(fixture.DataSource);
        CreateRoomResultDto room = await directory.CreateRoomAsync(host.UserId, host.DisplayName, 5, "replica-c14", CancellationToken.None);

        for (int i = 1; i <= 22; i++)
        {
            await directory.JoinRoomAsPlayerAsync(
                room.RoomCode,
                Guid.NewGuid().ToString("D").ToLowerInvariant(),
                null,
                $"LobbyGuest_{i:D2}",
                CancellationToken.None);
        }

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            directory.GetRoomPlayersPageAsync(room.RoomCode, Guid.NewGuid(), page: 1, pageSize: 10, CancellationToken.None));

        RoomPlayersPageDto page1 = await directory.GetRoomPlayersPageAsync(room.RoomCode, host.UserId, page: 1, pageSize: 10, CancellationToken.None);
        RoomPlayersPageDto page2 = await directory.GetRoomPlayersPageAsync(room.RoomCode, host.UserId, page: 2, pageSize: 10, CancellationToken.None);
        RoomPlayersPageDto page3 = await directory.GetRoomPlayersPageAsync(room.RoomCode, host.UserId, page: 99, pageSize: 10, CancellationToken.None);

        Assert.Equal(22, page1.TotalCount);
        Assert.Equal(3, page1.TotalPages);
        Assert.Equal(1, page1.Page);
        Assert.Equal(10, page1.Players.Count);

        Assert.Equal(2, page2.Page);
        Assert.Equal(10, page2.Players.Count);

        Assert.Equal(3, page3.Page);
        Assert.Equal(2, page3.Players.Count);

        HashSet<string> allNames = page1.Players.Concat(page2.Players).Concat(page3.Players)
            .Select(p => p.DisplayName)
            .ToHashSet(StringComparer.Ordinal);
        Assert.Equal(22, allNames.Count);

        // Disconnected players are excluded from lobby pages and shrink TotalPages cleanly
        await using NpgsqlConnection conn = await fixture.DataSource.OpenConnectionAsync();
        await conn.ExecuteAsync(
            "UPDATE room_players SET is_connected = false WHERE room_code = @RoomCode AND display_name IN ('LobbyGuest_21', 'LobbyGuest_22');",
            new { room.RoomCode });

        RoomPlayersPageDto shrunk = await directory.GetRoomPlayersPageAsync(room.RoomCode, host.UserId, page: 3, pageSize: 10, CancellationToken.None);
        Assert.Equal(20, shrunk.TotalCount);
        Assert.Equal(2, shrunk.TotalPages);
        Assert.Equal(2, shrunk.Page);
        Assert.Equal(10, shrunk.Players.Count);
    }

    [Fact]
    public async Task HealthEndpoint_EmitsNpgsqlClientSpanUnderAspNetCoreServerTrace()
    {
        string? connectionString = Environment.GetEnvironmentVariable("MUSICALLY_TEST_DB");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        ConcurrentQueue<Activity> exported = new();

        await using WebApplicationFactory<Program> factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Staging");
            builder.UseSetting("DBConnectionString", connectionString);
            builder.UseSetting("Cors:AllowedOrigins:0", "https://musically.test");
            builder.ConfigureServices(services =>
            {
                services.ConfigureOpenTelemetryTracerProvider((_, tracing) =>
                    tracing.AddProcessor(new SimpleActivityExportProcessor(new InMemoryPostgresActivityExporter(exported))));
            });
        });

        using HttpClient client = factory.Server.CreateClient();
        const string expectedTraceId = "5af92f3577b34da6a3ce929d0e0e4799";
        using HttpRequestMessage request = new(HttpMethod.Get, "/health");
        request.Headers.TryAddWithoutValidation(
            "traceparent",
            $"00-{expectedTraceId}-00f067aa0ba902b7-01");

        HttpResponseMessage response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        Assert.Contains(
            exported,
            a => a.Kind == ActivityKind.Server &&
                 string.Equals(a.TraceId.ToHexString(), expectedTraceId, StringComparison.OrdinalIgnoreCase));

        Assert.Contains(
            exported,
            a => a.Kind == ActivityKind.Client &&
                 string.Equals(a.TraceId.ToHexString(), expectedTraceId, StringComparison.OrdinalIgnoreCase) &&
                 a.Source.Name.Contains("Npgsql", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task StageDisplayToken_PersistsRotatesAndSurvivesRoomRecovery()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        IOptions<AuthOptions> options = Options.Create(new AuthOptions());
        UserSyncService userSync = new(fixture.DataSource, options);
        UserRecord host = await userSync.UpsertUserFromPrincipalAsync(
            BuildOidcPrincipal("stage-host-sub", "stage-host@musically.test", "Stage Host"),
            CancellationToken.None);

        PostgresRoomDirectoryService directory = new(fixture.DataSource);
        PostgresRoomStateStore stateStore = new(fixture.DataSource);

        CreateRoomResultDto created = await directory.CreateRoomAsync(
            host.UserId,
            "Stage Host",
            totalRounds: 2,
            ownerInstanceId: "stage-node-1",
            CancellationToken.None);
        Assert.False(string.IsNullOrWhiteSpace(created.DisplayToken));

        string guestSid = Guid.NewGuid().ToString("D").ToLowerInvariant();
        await directory.JoinRoomAsPlayerAsync(created.RoomCode, guestSid, null, "Stage Guest", CancellationToken.None);

        (RoomSyncSnapshotDto displaySnap, RoomMusicSourceMetadata meta) =
            await directory.JoinRoomAsDisplayWithMetadataAsync(created.RoomCode, created.DisplayToken!, CancellationToken.None);
        Assert.Equal(created.RoomCode, displaySnap.RoomCode);
        Assert.Null(displaySnap.HostPlaybackUri);
        Assert.Null(displaySnap.HostActiveSong);
        Assert.False(string.IsNullOrWhiteSpace(meta.DisplayTokenHash));

        RoomPlayersPageDto page = await directory.GetDisplayPlayersPageAsync(
            created.RoomCode,
            created.DisplayToken!,
            page: 1,
            pageSize: 10,
            CancellationToken.None);
        Assert.Equal(1, page.TotalCount);
        Assert.Equal("Stage Guest", page.Players[0].DisplayName);

        // Rotate display token hash and verify old token is rejected while new token succeeds
        string rotatedToken = Musically.API.Security.SecurityGuards.GenerateHostToken();
        string rotatedHash = Musically.API.Security.SecurityGuards.HashHostToken(rotatedToken);
        await stateStore.UpdateDisplayTokenHashAsync(created.RoomCode, rotatedHash, CancellationToken.None);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            directory.JoinRoomAsDisplayWithMetadataAsync(created.RoomCode, created.DisplayToken!, CancellationToken.None));

        (RoomSyncSnapshotDto rotatedSnap, _) =
            await directory.JoinRoomAsDisplayWithMetadataAsync(created.RoomCode, rotatedToken, CancellationToken.None);
        Assert.Equal(created.RoomCode, rotatedSnap.RoomCode);

        // Seed a track, start a round, mark heartbeat stale, and verify ClaimAbandonedActiveRoomsAsync recovers DisplayTokenHash
        await using NpgsqlConnection conn = await fixture.DataSource.OpenConnectionAsync();
        await conn.ExecuteAsync(
            "INSERT INTO tracks (raw_title, clean_title, artist_name, provider_type, audio_url, is_active) VALUES ('Stage Song', 'Stage Song', 'Stage Artist', 'local', '/media/test', true);");
        await stateStore.StartRoundAsync(created.RoomCode, host.UserId, created.HostToken, 1, "____", CancellationToken.None);
        await conn.ExecuteAsync(
            "UPDATE rooms SET heartbeat_utc = now() - interval '15 seconds' WHERE room_code = @RoomCode;",
            new { created.RoomCode });

        IReadOnlyList<RecoveredRoomRecord> recovered = await stateStore.ClaimAbandonedActiveRoomsAsync(
            "stage-node-2",
            TimeSpan.FromSeconds(5),
            CancellationToken.None);
        RecoveredRoomRecord? match = recovered.FirstOrDefault(r => r.RoomCode == created.RoomCode);
        Assert.NotNull(match);
        Assert.Equal(rotatedHash, match!.DisplayTokenHash);
    }

    private sealed class InMemoryPostgresActivityExporter(ConcurrentQueue<Activity> exported) : BaseExporter<Activity>
    {
        public override ExportResult Export(in Batch<Activity> batch)
        {
            foreach (Activity activity in batch)
            {
                exported.Enqueue(activity);
            }
            return ExportResult.Success;
        }
    }

    private static ClaimsPrincipal BuildOidcPrincipal(string subject, string email, string name) =>
        new(new ClaimsIdentity(
        [
            new Claim("sub", subject),
            new Claim("email", email),
            new Claim("email_verified", "true"),
            new Claim("name", name)
        ],
        "oidc"));
}
