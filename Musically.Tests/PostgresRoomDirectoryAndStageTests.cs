using Musically.API.Game;
using Dapper;
using Microsoft.Extensions.Options;
using Musically.API.Auth;
using Musically.API.Contracts;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.Rooms.Postgres;
using Musically.API.Persistence.RoomState;
using Musically.API.Persistence.RoomState.Postgres;
using Musically.API.Security;
using Musically.Tests.Infrastructure;
using Npgsql;

namespace Musically.Tests;

[Collection(nameof(PostgresPersistenceCollection))]
public sealed class PostgresRoomDirectoryAndStageTests(PostgresDatabaseFixture fixture) : IAsyncLifetime
{
    public Task InitializeAsync() =>
        fixture.DataSource is null
            ? Task.CompletedTask
            : TestMigrationRunner.TruncateAllTablesAsync(fixture.DataSource);

    public Task DisposeAsync() => Task.CompletedTask;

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
            PostgresDatabaseFixture.BuildOidcPrincipal("host-subject-pg", "host@musically.test", "Host PG"),
            CancellationToken.None);

        PostgresRoomCreationStore creation = new(fixture.DataSource);
        PostgresRoomMembershipStore membership = new(fixture.DataSource);

        CreateRoomResultDto created = await creation.CreateRoomAsync(
            host.UserId,
            "Host PG",
            12,
            "replica-pg-1",
            cancellationToken: CancellationToken.None);

        string hostRoomCode = await membership.JoinRoomAsHostAsync(
            created.RoomCode,
            created.HostToken,
            host.UserId,
            CancellationToken.None);
        Assert.Equal(created.RoomCode, hostRoomCode);
        RoomSyncSnapshotDto hostSnap = await membership.JoinRoomAsDisplayAsync(
            created.RoomCode,
            created.DisplayToken!,
            CancellationToken.None);
        Assert.Equal(12, hostSnap.TotalRounds);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            membership.JoinRoomAsHostAsync(created.RoomCode, "wrong-token", host.UserId, CancellationToken.None));

        CreateRoomResultDto rotated =
            await membership.RecoverHostTokenAsync(created.RoomCode, host.UserId, CancellationToken.None);
        Assert.NotEqual(created.HostToken, rotated.HostToken);
        Assert.Equal(created.RoomCode, rotated.RoomCode);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            membership.JoinRoomAsHostAsync(created.RoomCode, created.HostToken, host.UserId, CancellationToken.None));

        string guestSessionId = Guid.NewGuid().ToString("D").ToUpperInvariant();
        PlayerJoinDirectoryResult guestJoin = await membership.JoinRoomAsPlayerAsync(
            created.RoomCode,
            guestSessionId,
            null,
            "Zed Guest",
            CancellationToken.None);

        // Reconnecting with lowercase UUIDv4 updates the same player row instead of duplicating
        await membership.JoinRoomAsPlayerAsync(
            created.RoomCode,
            guestSessionId.ToLowerInvariant(),
            null,
            "Zed Guest",
            CancellationToken.None);

        string registeredSessionId = Guid.NewGuid().ToString("D");
        PlayerJoinDirectoryResult regJoin = await membership.JoinRoomAsPlayerAsync(
            created.RoomCode,
            registeredSessionId,
            host.UserId,
            "Alice Pro",
            CancellationToken.None);

        Assert.Equal(2, regJoin.ActivePlayerCount);
        RoomSyncSnapshotDto rosterSnap = await membership.JoinRoomAsDisplayAsync(
            created.RoomCode,
            created.DisplayToken!,
            CancellationToken.None);
        Assert.Equal(2, rosterSnap.TopPlayers.Count);
        Assert.Equal("Alice Pro", rosterSnap.TopPlayers[0].DisplayName);
        Assert.True(rosterSnap.TopPlayers[0].IsRegistered);
        Assert.Equal("Zed Guest", rosterSnap.TopPlayers[1].DisplayName);
        Assert.False(rosterSnap.TopPlayers[1].IsRegistered);
        Assert.DoesNotContain(rosterSnap.TopPlayers, p =>
            p.PlayerId == Guid.Parse(guestSessionId) || p.PlayerId == Guid.Parse(registeredSessionId));
        Assert.Equal(guestJoin.CallerPublicPlayerId, rosterSnap.TopPlayers[1].PlayerId);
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
            PostgresDatabaseFixture.BuildOidcPrincipal("card014-host", "c14host@musically.test", "Card14 Host"),
            CancellationToken.None);

        PostgresRoomCreationStore creation = new(fixture.DataSource);
        PostgresRoomMembershipStore membership = new(fixture.DataSource);
        PostgresRoomRosterReader roster = new(fixture.DataSource);

        CreateRoomResultDto room = await creation.CreateRoomAsync(host.UserId, host.DisplayName, 5, "replica-c14", cancellationToken: CancellationToken.None);

        for (int i = 1; i <= 22; i++)
        {
            await membership.JoinRoomAsPlayerAsync(
                room.RoomCode,
                Guid.NewGuid().ToString("D").ToLowerInvariant(),
                null,
                $"LobbyGuest_{i:D2}",
                CancellationToken.None);
        }

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            roster.GetRoomPlayersPageAsync(room.RoomCode, Guid.NewGuid(), page: 1, pageSize: 10, CancellationToken.None));

        RoomPlayersPageDto page1 = await roster.GetRoomPlayersPageAsync(room.RoomCode, host.UserId, page: 1, pageSize: 10, CancellationToken.None);
        RoomPlayersPageDto page2 = await roster.GetRoomPlayersPageAsync(room.RoomCode, host.UserId, page: 2, pageSize: 10, CancellationToken.None);
        RoomPlayersPageDto page3 = await roster.GetRoomPlayersPageAsync(room.RoomCode, host.UserId, page: 99, pageSize: 10, CancellationToken.None);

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

        RoomPlayersPageDto shrunk = await roster.GetRoomPlayersPageAsync(room.RoomCode, host.UserId, page: 3, pageSize: 10, CancellationToken.None);
        Assert.Equal(20, shrunk.TotalCount);
        Assert.Equal(2, shrunk.TotalPages);
        Assert.Equal(2, shrunk.Page);
        Assert.Equal(10, shrunk.Players.Count);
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
            PostgresDatabaseFixture.BuildOidcPrincipal("stage-host-sub", "stage-host@musically.test", "Stage Host"),
            CancellationToken.None);

        PostgresRoomCreationStore creation = new(fixture.DataSource);
        PostgresRoomMembershipStore membership = new(fixture.DataSource);
        PostgresRoomLifecycleStore lifecycle = new(fixture.DataSource);
        PostgresRoundStore roundStore = new(fixture.DataSource);
        PostgresRoomRecoveryStore recoveryStore = new(fixture.DataSource);

        CreateRoomResultDto created = await creation.CreateRoomAsync(
            host.UserId,
            "Stage Host",
            totalRounds: 2,
            ownerInstanceId: "stage-node-1",
            cancellationToken: CancellationToken.None);
        Assert.False(string.IsNullOrWhiteSpace(created.DisplayToken));

        string guestSid = Guid.NewGuid().ToString("D").ToLowerInvariant();
        await membership.JoinRoomAsPlayerAsync(created.RoomCode, guestSid, null, "Stage Guest", CancellationToken.None);

        RoomSyncSnapshotDto displaySnap =
            await membership.JoinRoomAsDisplayAsync(created.RoomCode, created.DisplayToken!, CancellationToken.None);
        Assert.Equal(created.RoomCode, displaySnap.RoomCode);
        Assert.Null(displaySnap.HostPlaybackUri);
        Assert.Null(displaySnap.HostActiveSong);

        await using (NpgsqlConnection metaConn = await fixture.DataSource.OpenConnectionAsync())
        {
            string? storedDisplayHash = await metaConn.ExecuteScalarAsync<string>(
                "SELECT display_token_hash FROM rooms WHERE room_code = @RoomCode;",
                new { created.RoomCode });
            Assert.False(string.IsNullOrWhiteSpace(storedDisplayHash));
        }

        Assert.Contains(displaySnap.TopPlayers, p => p.DisplayName == "Stage Guest");

        // Rotate display token hash and verify old token is rejected while new token succeeds
        string rotatedToken = SecurityGuards.GenerateHostToken();
        string rotatedHash = SecurityGuards.HashHostToken(rotatedToken);
        await lifecycle.UpdateDisplayTokenHashAsync(created.RoomCode, rotatedHash, CancellationToken.None);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            membership.JoinRoomAsDisplayAsync(created.RoomCode, created.DisplayToken!, CancellationToken.None));

        RoomSyncSnapshotDto rotatedSnap =
            await membership.JoinRoomAsDisplayAsync(created.RoomCode, rotatedToken, CancellationToken.None);
        Assert.Equal(created.RoomCode, rotatedSnap.RoomCode);

        // Seed a track, start a round, mark heartbeat stale, and verify the atomic lease claims the room code
        // while the persisted display token hash rotation remains durable.
        await using NpgsqlConnection conn = await fixture.DataSource.OpenConnectionAsync();
        await conn.ExecuteAsync(
            "INSERT INTO tracks (raw_title, clean_title, artist_name, provider_type, audio_url, is_active) VALUES ('Stage Song', 'Stage Song', 'Stage Artist', 'local', '/media/test', true);");
        await roundStore.StartRoundAsync(created.RoomCode, host.UserId, created.HostToken, 1, 1, 1, "____");
        await conn.ExecuteAsync(
            "UPDATE rooms SET heartbeat_utc = now() - interval '15 seconds' WHERE room_code = @RoomCode;",
            new { created.RoomCode });

        IReadOnlyList<string> recovered = await recoveryStore.ClaimAbandonedActiveRoomsAsync(
            "stage-node-2",
            TimeSpan.FromSeconds(5),
            includeOwnedOnStartup: false,
            CancellationToken.None);
        Assert.Contains(created.RoomCode, recovered);

        string? claimedDisplayHash = await conn.ExecuteScalarAsync<string>(
            "SELECT display_token_hash FROM rooms WHERE room_code = @RoomCode;",
            new { created.RoomCode });
        Assert.Equal(rotatedHash, claimedDisplayHash);
    }

    [Fact]
    public async Task StageDisplayPagination_ServesFromGrainBackedStageDisplay()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        IOptions<AuthOptions> options = Options.Create(new AuthOptions());
        UserSyncService userSync = new(fixture.DataSource, options);
        UserRecord host = await userSync.UpsertUserFromPrincipalAsync(
            PostgresDatabaseFixture.BuildOidcPrincipal("grain-stage-host", "grain-stage-host@musically.test", "Grain Stage Host"),
            CancellationToken.None);

        PostgresStoreBundle stores = new(fixture.DataSource);
        using EngineTestHarness harness = stores.CreateHarness(
            new FakeHubContext(),
            TimeProvider.System,
            ownerInstanceId: "grain-stage-node");

        CreateRoomResultDto created = await harness.Lifecycle.CreateRoomAsync(
            host.UserId,
            "Grain Stage Host",
            totalRounds: 2,
            connectionId: "conn-grain-host");
        string guestSid = Guid.NewGuid().ToString("D");
        await harness.Membership.JoinRoomAsPlayerAsync(
            created.RoomCode,
            guestSid,
            null,
            "Stage Guest",
            "conn-grain-guest");

        RoomPlayersPageDto page = await harness.StageDisplay.GetStageDisplayPlayersPageAsync(
            created.RoomCode,
            created.DisplayToken!,
            page: 1,
            pageSize: 10);
        Assert.Equal(1, page.TotalCount);
        Assert.Equal("Stage Guest", page.Players[0].DisplayName);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            harness.StageDisplay.GetStageDisplayPlayersPageAsync(created.RoomCode, "bad-token"));
    }

    [Fact]
    public async Task PostgresRoomAuthHelpers_SeparateAuthReadsFromReadModelSnapshot()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        IOptions<AuthOptions> options = Options.Create(new AuthOptions());
        UserSyncService userSync = new(fixture.DataSource, options);
        UserRecord host = await userSync.UpsertUserFromPrincipalAsync(
            PostgresDatabaseFixture.BuildOidcPrincipal("auth-sep-host", "auth-sep-host@musically.test", "Auth Sep Host"),
            CancellationToken.None);

        PostgresRoomCreationStore creation = new(fixture.DataSource);
        PostgresRoomMembershipStore membership = new(fixture.DataSource);
        CreateRoomResultDto created = await creation.CreateRoomAsync(
            host.UserId,
            "Auth Sep Host",
            4,
            "replica-pg-auth",
            cancellationToken: CancellationToken.None);

        string guestSid = Guid.NewGuid().ToString("D").ToLowerInvariant();
        await membership.JoinRoomAsPlayerAsync(created.RoomCode, guestSid, null, "Auth Guest", CancellationToken.None);

        await using NpgsqlConnection conn = await fixture.DataSource.OpenConnectionAsync();

        PostgresRoomAuthQueryHelpers.HostAuthRow hostAuth =
            await PostgresRoomAuthQueryHelpers.LoadHostAuthOrThrowAsync(conn, created.RoomCode, CancellationToken.None);
        Assert.Equal(host.UserId, hostAuth.HostUserId);
        Assert.Equal(SecurityGuards.HashHostToken(created.HostToken), hostAuth.HostTokenHash);

        PostgresRoomAuthQueryHelpers.DisplayAuthRow displayAuth =
            await PostgresRoomAuthQueryHelpers.LoadDisplayAuthOrThrowAsync(conn, created.RoomCode, CancellationToken.None);
        Assert.Equal(SecurityGuards.HashHostToken(created.DisplayToken!), displayAuth.DisplayTokenHash);

        PostgresRoomAuthQueryHelpers.HostOwnerRow owner =
            await PostgresRoomAuthQueryHelpers.LoadHostOwnerOrThrowAsync(conn, created.RoomCode, CancellationToken.None);
        Assert.Equal(host.UserId, owner.HostUserId);

        RoomSyncSnapshotDto snapshot =
            await PostgresRoomQueryHelpers.LoadRoomSnapshotAsync(conn, created.RoomCode, CancellationToken.None);
        Assert.Equal(created.RoomCode, snapshot.RoomCode);
        Assert.Equal(4, snapshot.TotalRounds);
        Assert.Equal("Auth Guest", Assert.Single(snapshot.TopPlayers).DisplayName);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            PostgresRoomAuthQueryHelpers.LoadHostAuthOrThrowAsync(conn, "MISSING1", CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            PostgresRoomQueryHelpers.LoadRoomSnapshotAsync(conn, "MISSING1", CancellationToken.None));
    }
}
