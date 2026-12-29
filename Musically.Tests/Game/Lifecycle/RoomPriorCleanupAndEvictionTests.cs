using Musically.API.Contracts;
using Musically.API.Contracts.Replay;
using Musically.API.Game;
using Musically.API.Game.Engine;
using Musically.API.Game.Grains;
using Musically.API.Game.Replay;
using Musically.API.Hubs;
using Musically.API.Persistence.Rooms;
using Musically.API.Security;
using Musically.Tests.Infrastructure;

namespace Musically.Tests.Game;

[Collection(nameof(PostgresPersistenceCollection))]
public sealed class RoomPriorCleanupAndEvictionTests(PostgresDatabaseFixture fixture) : IAsyncLifetime
{
    public Task InitializeAsync() =>
        fixture.DataSource is null
            ? Task.CompletedTask
            : TestMigrationRunner.TruncateAllTablesAsync(fixture.DataSource);

    public Task DisposeAsync() => Task.CompletedTask;
    private static readonly DateTimeOffset BaseUtc = new(2026, 12, 14, 19, 0, 0, TimeSpan.Zero);

    private static SelectedTrack CreateDemoTrack() =>
        new(
            Guid.NewGuid(),
            "Neon Skyline (Extended Mix)",
            "Neon Skyline",
            "Sample Quartet",
            null,
            "local",
            "/media/neon.mp3",
            0,
            60_000);

    [Fact]
    public async Task CreateRoom_ProtectsDisconnectedLobbyWithin3Hours_AndSilentlyFinishesOnceExpired()
    {
        ManualTimeProvider time = new(BaseUtc);
        if (fixture.DataSource is null) return;
        PostgresStoreBundle stores = new(fixture.DataSource);
        await stores.SeedTracksAsync([CreateDemoTrack()]);
        FakeHubContext hub = new();
        using EngineTestHarness harness = stores.CreateHarness(hub, time);

        Guid hostId = Guid.NewGuid();
        CreateRoomResultDto first = await harness.Lifecycle.CreateRoomAsync(
            hostId,
            "DJ Alpha",
            totalRounds: 2,
            connectionId: "conn-host-1");

        // Host navigates away (< 3h Lobby grace): room stays protected & proactive lookup returns it cleanly.
        await harness.Grains.GetGrain<IRoomGrain>(first.RoomCode)
            .HandleDisconnectAsync(ConnectionRole.Host, null, "conn-host-1");

        time.Advance(TimeSpan.FromMinutes(20));
        ActiveHostRoomDto? activeWithinGrace = await harness.Lifecycle.GetActiveHostRoomAsync(hostId);
        Assert.NotNull(activeWithinGrace);
        Assert.Equal(first.RoomCode, activeWithinGrace.RoomCode);
        Assert.False(activeWithinGrace.HasLiveConnection);

        InvalidOperationException conflict = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            harness.Lifecycle.CreateRoomAsync(hostId, "DJ Alpha", totalRounds: 2, connectionId: "conn-host-2"));
        Assert.StartsWith($"ACTIVE_HOST_ROOM:{first.RoomCode}:", conflict.Message, StringComparison.Ordinal);

        // Advance past 3h Lobby grace: lookup and CreateGameRoom silently close the expired Lobby and create the new one.
        time.Advance(TimeSpan.FromHours(3));
        Assert.Null(await harness.Lifecycle.GetActiveHostRoomAsync(hostId));
        Assert.Equal(RoomStatus.Finished, await stores.RoomLifecycle.GetRoomStatusAsync(first.RoomCode));

        CreateRoomResultDto second = await harness.Lifecycle.CreateRoomAsync(
            hostId,
            "DJ Alpha",
            totalRounds: 2,
            connectionId: "conn-host-2");

        Assert.NotEqual(first.RoomCode, second.RoomCode);
        Assert.Equal(RoomStatus.Lobby, await stores.RoomLifecycle.GetRoomStatusAsync(second.RoomCode));
    }

    [Fact]
    public async Task CloseOpenHostRoom_FinishesOwnedRoomForHost_AndRejectsNonOwner()
    {
        ManualTimeProvider time = new(BaseUtc);
        if (fixture.DataSource is null) return;
        PostgresStoreBundle stores = new(fixture.DataSource);
        await stores.SeedTracksAsync([CreateDemoTrack()]);
        FakeHubContext hub = new();
        using EngineTestHarness harness = stores.CreateHarness(hub, time);

        Guid ownerId = Guid.NewGuid();
        Guid intruderId = Guid.NewGuid();
        CreateRoomResultDto created = await harness.Lifecycle.CreateRoomAsync(ownerId, "DJ Owner", totalRounds: 2, "conn-1");

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            harness.Lifecycle.CloseOpenHostRoomAsync(intruderId, created.RoomCode));
        Assert.Equal(RoomStatus.Lobby, await stores.RoomLifecycle.GetRoomStatusAsync(created.RoomCode));

        await harness.Lifecycle.CloseOpenHostRoomAsync(ownerId, created.RoomCode);
        Assert.Equal(RoomStatus.Finished, await stores.RoomLifecycle.GetRoomStatusAsync(created.RoomCode));
        Assert.Null(await harness.Lifecycle.GetActiveHostRoomAsync(ownerId));
    }

    [Fact]
    public async Task CreateRoom_FinishesUnattachedRoomsFirst_AndRejectsWithConflict_ThenReplacesWhenConfirmed()
    {
        ManualTimeProvider time = new(BaseUtc);
        if (fixture.DataSource is null) return;
        PostgresStoreBundle stores = new(fixture.DataSource);
        await stores.SeedTracksAsync([CreateDemoTrack()]);
        FakeHubContext hub = new();
        using EngineTestHarness harness = stores.CreateHarness(hub, time);

        Guid hostId = Guid.NewGuid();

        // Active live room owned by the host with a connected socket.
        CreateRoomResultDto liveRoom = await harness.Lifecycle.CreateRoomAsync(
            hostId,
            "DJ Beta",
            totalRounds: 2,
            connectionId: "conn-live");

        // Also seed a dehydrated/unattached stale room for the same host without an active grain connection.
        string staleCode = "STALE1";
        await using (Npgsql.NpgsqlConnection conn = await fixture.DataSource.OpenConnectionAsync())
        {
            await using Npgsql.NpgsqlCommand cmd = new(
                """
                INSERT INTO rooms (room_code, host_user_id, host_name, host_token_hash, status, total_rounds, songs_per_round, owner_instance_id)
                VALUES (@Code, @HostId, 'DJ Beta', @TokenHash, 'Lobby', 2, 1, 'dead-node');
                """,
                conn);
            cmd.Parameters.AddWithValue("Code", staleCode);
            cmd.Parameters.AddWithValue("HostId", hostId);
            cmd.Parameters.AddWithValue("TokenHash", SecurityGuards.HashHostToken(SecurityGuards.GenerateHostToken()));
            await cmd.ExecuteNonQueryAsync();
        }

        InvalidOperationException conflictEx = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            harness.Lifecycle.CreateRoomAsync(
                hostId,
                "DJ Beta",
                totalRounds: 2,
                connectionId: "conn-new-tab"));

        Assert.StartsWith($"ACTIVE_HOST_ROOM:{liveRoom.RoomCode}:", conflictEx.Message, StringComparison.Ordinal);

        // Stale unattached room MUST have been silently closed even though CreateGameRoom rejected for the live room.
        Assert.Equal(RoomStatus.Finished, await stores.RoomLifecycle.GetRoomStatusAsync(staleCode));
        Assert.Equal(RoomStatus.Lobby, await stores.RoomLifecycle.GetRoomStatusAsync(liveRoom.RoomCode));

        // Explicitly replacing finishes the connected live room and creates a fresh lobby cleanly.
        CreateRoomResultDto replacement = await harness.Lifecycle.CreateRoomAsync(
            hostId,
            "DJ Beta",
            totalRounds: 2,
            connectionId: "conn-new-tab",
            autoAdvance: false,
            summaryDurationMs: RoomRuntimeState.DefaultSummaryDurationMs,
            providerType: "local",
            externalPlaylistId: null,
            songsPerRound: 1,
            roundConfigs: null,
            scoringMode: ScoringMode.Absolute,
            replaceExistingRoom: true);

        Assert.NotEqual(liveRoom.RoomCode, replacement.RoomCode);
        Assert.Equal(RoomStatus.Finished, await stores.RoomLifecycle.GetRoomStatusAsync(liveRoom.RoomCode));
        Assert.Equal(RoomStatus.Lobby, await stores.RoomLifecycle.GetRoomStatusAsync(replacement.RoomCode));
        Assert.Single(
            hub.GetByMethod("GameEnded"),
            c => c.Target.Contains(RoomDomainRules.HostGroup(liveRoom.RoomCode), StringComparison.Ordinal));
    }

    [Fact]
    public async Task Recovery_ExpiresStaleActiveOver65MinAndLobbyOver3Hours_WhilePreservingRecentRooms()
    {
        ManualTimeProvider time = new(BaseUtc);
        if (fixture.DataSource is null) return;
        PostgresStoreBundle stores = new(fixture.DataSource);
        await stores.SeedTracksAsync([CreateDemoTrack()]);
        FakeHubContext hub = new();
        using EngineTestHarness harness = stores.CreateHarness(hub, time);

        // Seed 4 unrecovered rows covering 3h Lobby / 65m Active abandonment thresholds.
        await using (Npgsql.NpgsqlConnection conn = await fixture.DataSource.OpenConnectionAsync())
        {
            await using Npgsql.NpgsqlCommand cmd = new(
                """
                INSERT INTO users (user_id, logto_subject, email, display_name)
                VALUES ('22222222-2222-4222-8222-222222222222', 'evict-host', 'evict@musically.test', 'Host')
                ON CONFLICT (user_id) DO NOTHING;

                INSERT INTO rooms (room_code, host_user_id, host_name, host_token_hash, status, total_rounds, songs_per_round, owner_instance_id, heartbeat_utc)
                VALUES
                    ('OLDACT', '22222222-2222-4222-8222-222222222222', 'Host', @T1, 'Paused', 2, 1, 'dead-node', @OldAct),
                    ('OLDLOB', '22222222-2222-4222-8222-222222222222', 'Host', @T2, 'Lobby',  2, 1, 'dead-node', @OldLob),
                    ('FRSHLB', '22222222-2222-4222-8222-222222222222', 'Host', @T3, 'Lobby',  2, 1, 'dead-node', @FrshLb),
                    ('RECACT', '22222222-2222-4222-8222-222222222222', 'Host', @T4, 'Paused', 2, 1, 'dead-node', @RecAct);
                """,
                conn);
            cmd.Parameters.AddWithValue("T1", SecurityGuards.HashHostToken("t1"));
            cmd.Parameters.AddWithValue("T2", SecurityGuards.HashHostToken("t2"));
            cmd.Parameters.AddWithValue("T3", SecurityGuards.HashHostToken("t3"));
            cmd.Parameters.AddWithValue("T4", SecurityGuards.HashHostToken("t4"));
            cmd.Parameters.AddWithValue("OldAct", (DateTimeOffset.UtcNow - TimeSpan.FromMinutes(66)).UtcDateTime);
            cmd.Parameters.AddWithValue("OldLob", (DateTimeOffset.UtcNow - TimeSpan.FromMinutes(181)).UtcDateTime);
            cmd.Parameters.AddWithValue("FrshLb", (DateTimeOffset.UtcNow - TimeSpan.FromMinutes(170)).UtcDateTime);
            cmd.Parameters.AddWithValue("RecAct", (DateTimeOffset.UtcNow - TimeSpan.FromMinutes(64)).UtcDateTime);
            await cmd.ExecuteNonQueryAsync();
        }

        await harness.Recovery.RecoverAbandonedRoomsAsync(includeOwnedOnStartup: true);

        Assert.Equal(RoomStatus.Finished, await stores.RoomLifecycle.GetRoomStatusAsync("OLDACT"));
        Assert.Equal(RoomStatus.Finished, await stores.RoomLifecycle.GetRoomStatusAsync("OLDLOB"));
        Assert.Equal(RoomStatus.Lobby, await stores.RoomLifecycle.GetRoomStatusAsync("FRSHLB"));
        Assert.Equal(RoomStatus.Paused, await stores.RoomLifecycle.GetRoomStatusAsync("RECACT"));
    }

    [Fact]
    public async Task FinishedRoom_ZeroConnections_KeepsReplayAndGuestClaimServableWithoutWakingGrain()
    {
        ManualTimeProvider time = new(BaseUtc);
        if (fixture.DataSource is null) return;
        PostgresStoreBundle stores = new(fixture.DataSource);
        await stores.SeedTracksAsync([CreateDemoTrack()]);
        FakeHubContext hub = new();
        using EngineTestHarness harness = stores.CreateHarness(hub, time);

        Guid hostId = Guid.NewGuid();
        CreateRoomResultDto room = await harness.Lifecycle.CreateRoomAsync(
            hostId,
            "DJ Replay",
            totalRounds: 1,
            connectionId: "conn-host");

        // Start one song so SongsPlayed > 0 and replay has recorded round events.
        await harness.StartNextRoundWithStageAsync(room.RoomCode, hostId, room.HostToken);
        Guid roundId = (Guid)hub.GetByMethod("LoadTrack")[0].Args[0]!;
        await harness.Playback.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, roundId);

        string guestSid = Guid.NewGuid().ToString("D");
        await harness.Membership.JoinRoomAsPlayerAsync(room.RoomCode, guestSid, userId: null, "Guest One", "conn-p1");

        // Finish game and disconnect both clients.
        await harness.Flow.FinishGameAsync(room.RoomCode, hostId, room.HostToken);
        await harness.DrainEventSinkAsync();

        await harness.Grains.GetGrain<IRoomGrain>(room.RoomCode)
            .HandleDisconnectAsync(ConnectionRole.Host, null, "conn-host");
        await harness.Grains.GetGrain<IRoomGrain>(room.RoomCode)
            .HandleDisconnectAsync(ConnectionRole.Player, guestSid, "conn-p1");
        await harness.DrainEventSinkAsync();

        // Simulate post-idle Orleans deactivation by unregistering the grain from ActiveRoomRegistry.
        harness.ActiveRooms.UnregisterDeactivated(room.RoomCode);
        Assert.False(harness.ActiveRooms.IsActive(room.RoomCode));

        // Guest claim + roster fallback + Replay all continue serving persisted state without re-activating the grain.
        await harness.Membership.LinkClaimedPlayerSessionAsync(guestSid, Guid.NewGuid());
        RoomPlayersPageDto page = await harness.Membership.GetRoomPlayersPageAsync(room.RoomCode, hostId);
        Assert.Empty(page.Players);
        Assert.False(harness.ActiveRooms.IsActive(room.RoomCode));

        RoomReplayLookupOutcome replayOutcome = await harness.Replay.GetReplayAsync(room.RoomCode);
        GameTapeReplayDto replay = Assert.IsType<GameTapeReplayDto>(replayOutcome.Value);
        Assert.Equal(room.RoomCode, replay.RoomCode);
        Assert.Equal(RoomStatus.Finished, replay.Status);
        Assert.Equal(1, replay.PlayedSongsCount);
        Assert.False(harness.ActiveRooms.IsActive(room.RoomCode));
    }
}
