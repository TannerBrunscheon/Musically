using System.Security.Claims;
using System.Xml.Linq;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Musically.API.Auth;
using Musically.API.Contracts;
using Musically.API.Hubs;
using Npgsql;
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

        await using NpgsqlConnection conn = await DataSource.OpenConnectionAsync();
        bool alreadyMigrated = await TableExistsAsync(conn, "room_players");
        if (!alreadyMigrated)
        {
            await using (NpgsqlCommand v1Cmd = new(v1Sql, conn))
            {
                await v1Cmd.ExecuteNonQueryAsync();
            }

            await using (NpgsqlCommand v2Cmd = new(v2Sql, conn))
            {
                await v2Cmd.ExecuteNonQueryAsync();
            }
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
}
