using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Game.Engine;
using Musically.API.Game.Grains;
using Musically.API.Game.Shared;
using Musically.API.Gateways;
using Musically.API.Hubs;
using Musically.API.Persistence.Projectors;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.RoomState;
using Musically.API.Persistence.Shared;
using Musically.API.Security;
using Musically.Tests.Infrastructure;

namespace Musically.Tests.Game;

[Collection(nameof(PostgresPersistenceCollection))]
public sealed class RoomLifecycleServiceTests(PostgresDatabaseFixture fixture) : IAsyncLifetime
{
    public Task InitializeAsync() =>
        fixture.DataSource is null
            ? Task.CompletedTask
            : TestMigrationRunner.TruncateAllTablesAsync(fixture.DataSource);

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task PlayerJoinsColdRoomBeforeHost_HostJoinAndRecoverPopulateHostUserId_AllowingFinishGame()
    {
        if (fixture.DataSource is null) return;
        ManualTimeProvider time = new(new DateTimeOffset(2026, 12, 2, 18, 0, 0, TimeSpan.Zero));
        PostgresStoreBundle stores = new(fixture.DataSource);
        await stores.SeedTracksAsync(
        [
            new SelectedTrack(
                Guid.Parse("33333333-3333-4333-8333-333333333333"),
                "Paper Lanterns",
                "Paper Lanterns",
                "glass & cedar",
                null,
                "local",
                "/media/33333333-3333-4333-8333-333333333333",
                0,
                30000)
        ]);
        FakeHubContext hub = new();

        // Room created on a prior silo and persisted as a RoomCreatedEvent (events survive the restart).
        Guid hostId = Guid.NewGuid();
        CreateRoomResultDto created;
        using (EngineTestHarness origin = stores.CreateHarness(hub, time, "node-origin"))
        {
            created = await origin.Lifecycle.CreateRoomAsync(hostId, "Cold Host", 5, "conn-origin");
            await origin.DisposeAndDrainAsync();
        }

        using EngineTestHarness harness = stores.CreateHarness(hub, time, "node-cold");

        // Player joins cold room BEFORE host reconnects; the grain hydrates from the persisted event stream.
        string playerSid = Guid.NewGuid().ToString("D");
        await harness.Membership.JoinRoomAsPlayerAsync(created.RoomCode, playerSid, null, "Early Player", "conn-p1");

        Assert.True(harness.TryGetRoomState(created.RoomCode, out RoomRuntimeState? state));
        Assert.Equal(hostId, state!.HostUserId);

        // Host joins -> rebinds the recovered host identity so StartNextRound & FinishGame succeed.
        await harness.Membership.JoinRoomAsHostAsync(created.RoomCode, created.HostToken, hostId, "conn-host-1");
        Assert.Equal(hostId, state.HostUserId);

        await harness.StartNextRoundWithStageAsync(created.RoomCode, hostId, created.HostToken);
        Guid roundId = (Guid)hub.GetByMethod("LoadTrack")[0].Args[0]!;
        await harness.Playback.ConfirmPlaybackStartedAsync(created.RoomCode, hostId, created.HostToken, roundId);
        await harness.Guessing.SubmitGuessAsync(created.RoomCode, playerSid, roundId, "Paper Lanterns", connectionId: "conn-p1");
        await harness.Guessing.SubmitGuessAsync(created.RoomCode, playerSid, roundId, "glass & cedar", connectionId: "conn-p1");
        await harness.ProcessTickAsync();
        Assert.Equal(RoomStatus.RoundSummary, state.Status);

        // Also test RecoverHostToken path on a second cold room where a player joined first.
        Guid hostId2 = Guid.NewGuid();
        CreateRoomResultDto created2;
        using (EngineTestHarness origin2 = stores.CreateHarness(hub, time, "node-origin-2"))
        {
            created2 = await origin2.Lifecycle.CreateRoomAsync(hostId2, "Cold Host 2", 5, "conn-origin-2");
            await origin2.DisposeAndDrainAsync();
        }

        await harness.Membership.JoinRoomAsPlayerAsync(created2.RoomCode, Guid.NewGuid().ToString("D"), null, "Early Player 2", "conn-p2");
        (CreateRoomResultDto recovered2, _) = await harness.Membership.RecoverHostTokenAsync(created2.RoomCode, hostId2, "conn-host-2");
        Assert.True(harness.TryGetRoomState(created2.RoomCode, out RoomRuntimeState? state2));
        Assert.Equal(hostId2, state2!.HostUserId);

        // FinishGame succeeds on room 1 (HostUserId properly populated)
        await harness.Flow.FinishGameAsync(created.RoomCode, hostId, created.HostToken);
        Assert.Equal(RoomStatus.Finished, state.Status);
        _ = recovered2;
    }

    [Fact]
    public async Task JoinRoomAsPlayerAsync_RejectsDuplicateUsernameCaseInsensitivelyInMemory()
    {
        (EngineTestHarness harness, _, _, _) = EngineTestHarness.CreateStrictHarness(fixture.DataSource!);
        using (harness)
        {
            CreateRoomResultDto room = await harness.Lifecycle.CreateRoomAsync(Guid.NewGuid(), "Host", 5, "conn-host");

            string sid1 = Guid.NewGuid().ToString("D").ToLowerInvariant();
            string sid2 = Guid.NewGuid().ToString("D").ToLowerInvariant();

            await harness.Membership.JoinRoomAsPlayerAsync(room.RoomCode, sid1, null, "SynthOtter", "conn-1");
            await harness.Membership.JoinRoomAsPlayerAsync(room.RoomCode, sid1, null, "SynthOtter", "conn-1b");

            InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                harness.Membership.JoinRoomAsPlayerAsync(room.RoomCode, sid2, null, "synthotter", "conn-2"));
            Assert.Contains("already taken", ex.Message, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task GetRoomPlayersPageAsync_ReturnsAllInMemoryPlayersPaginatedWithoutCap()
    {
        (EngineTestHarness harness, _, _, _) = EngineTestHarness.CreateStrictHarness(fixture.DataSource!);
        using (harness)
        {
            Guid hostId = Guid.NewGuid();
            CreateRoomResultDto room = await harness.Lifecycle.CreateRoomAsync(hostId, "Host", 5, "conn-host");

            for (int i = 1; i <= 20; i++)
            {
                await harness.Membership.JoinRoomAsPlayerAsync(
                    room.RoomCode,
                    Guid.NewGuid().ToString("D").ToLowerInvariant(),
                    null,
                    $"RoomPlayer_{i:D2}",
                    $"conn-p-{i}");
            }

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                harness.Membership.GetRoomPlayersPageAsync(room.RoomCode, Guid.NewGuid(), page: 1, pageSize: 10));

            RoomPlayersPageDto p1 = await harness.Membership.GetRoomPlayersPageAsync(room.RoomCode, hostId, page: 1, pageSize: 10);
            RoomPlayersPageDto p2 = await harness.Membership.GetRoomPlayersPageAsync(room.RoomCode, hostId, page: 2, pageSize: 10);

            Assert.Equal(20, p1.TotalCount);
            Assert.Equal(2, p1.TotalPages);
            Assert.Equal(10, p1.Players.Count);
            Assert.Equal(10, p2.Players.Count);
            Assert.Equal(20, p1.Players.Concat(p2.Players).Select(p => p.PlayerId).Distinct().Count());

            // Disconnect 11 players so connected roster shrinks from 20 -> 9 (2 pages -> 1 page) and page 2 clamps to 1
            for (int i = 10; i <= 20; i++)
            {
                await harness.Presence.HandleDisconnectAsync($"conn-p-{i}");
            }

            RoomPlayersPageDto afterDisconnect = await harness.Membership.GetRoomPlayersPageAsync(room.RoomCode, hostId, page: 2, pageSize: 10);
            Assert.Equal(9, afterDisconnect.TotalCount);
            Assert.Equal(1, afterDisconnect.TotalPages);
            Assert.Equal(1, afterDisconnect.Page);
            Assert.Equal(9, afterDisconnect.Players.Count);
        }
    }

    [Fact]
    public void GameHub_Slice1Methods_EnforceAuthorizeOnlyOnHostMethods()
    {
        Type hubType = typeof(GameHub);
        string[] hostOnlyMethods =
        [
            nameof(GameHub.GetDisplayToken),
            nameof(GameHub.RegenerateDisplayToken),
            nameof(GameHub.PausePlayback),
            nameof(GameHub.SkipCurrentSong)
        ];
        foreach (string methodName in hostOnlyMethods)
        {
            System.Reflection.MethodInfo? method = hubType.GetMethod(methodName);
            Assert.NotNull(method);
            Assert.NotEmpty(method!.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), inherit: true));
        }

        string[] anonymousDisplayMethods =
        [
            nameof(GameHub.JoinRoomAsDisplay),
            nameof(GameHub.GetDisplayPlayersPage)
        ];
        foreach (string methodName in anonymousDisplayMethods)
        {
            System.Reflection.MethodInfo? method = hubType.GetMethod(methodName);
            Assert.NotNull(method);
            Assert.Empty(method!.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), inherit: true));
        }
    }

    [Fact]
    public void GameHub_CreateRoomMethods_DefaultTotalRoundsMatchesFrontendDefault()
    {
        Assert.Equal(3, RoomDomainRules.DefaultTotalRounds);

        foreach (string methodName in new[] { nameof(GameHub.CreateGameRoom), nameof(GameHub.ReplaceAndCreateGameRoom) })
        {
            System.Reflection.MethodInfo? method = typeof(GameHub).GetMethod(methodName);
            Assert.NotNull(method);
            System.Reflection.ParameterInfo? totalRoundsParam = method!.GetParameters()
                .Single(p => p.Name == "totalRounds");
            Assert.True(totalRoundsParam.HasDefaultValue);
            Assert.Equal(RoomDomainRules.DefaultTotalRounds, totalRoundsParam.DefaultValue);
        }
    }

    [Fact]
    public void LifecycleDecisions_DecideDisconnect_HandlesMultiConnectionPlayerAndPlayingHostClock()
    {
        DateTimeOffset now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);
        Guid hostId = Guid.NewGuid();
        string hostToken = SecurityGuards.GenerateHostToken();
        RoomRuntimeState state = new("DEC1", hostId, "Host", SecurityGuards.HashHostToken(hostToken), 3);
        state.HydrateRecoveredStatus(RoomStatus.Playing);

        state.HostConnectionIds.Add("conn-host-1");
        state.HostConnectionIds.Add("conn-host-2");
        RoomPlayerState player = new()
        {
            PlayerSessionId = "sid-alice",
            PublicPlayerId = Guid.NewGuid(),
            DisplayName = "Alice",
            IsConnected = true,
            LastSeenUtc = now
        };
        player.ConnectionIds.Add("conn-p-1");
        player.ConnectionIds.Add("conn-p-2");
        state.PlayersBySessionId["sid-alice"] = player;

        // First host connection disconnect leaves second host connection active -> HostDisconnectedAtUtc stays null
        DisconnectOutcome firstHost = LifecycleDecisions.DecideDisconnect(
            state, ConnectionRole.Host, null, "conn-host-1", now);
        Assert.True(firstHost is DisconnectedHostOrDisplay);
        Assert.Null(state.HostDisconnectedAtUtc);

        // Final host connection disconnect while Playing -> stamps HostDisconnectedAtUtc
        DisconnectOutcome lastHost = LifecycleDecisions.DecideDisconnect(
            state, ConnectionRole.Host, null, "conn-host-2", now);
        Assert.True(lastHost is DisconnectedHostOrDisplay);
        Assert.Equal(now, state.HostDisconnectedAtUtc);

        // First player connection disconnect leaves player connected until final connection closes
        DisconnectOutcome firstPlayer = LifecycleDecisions.DecideDisconnect(
            state, ConnectionRole.Player, "sid-alice", "conn-p-1", now);
        Assert.True(firstPlayer is DisconnectedHostOrDisplay);
        Assert.True(player.IsConnected);

        DisconnectOutcome lastPlayer = LifecycleDecisions.DecideDisconnect(
            state, ConnectionRole.Player, "sid-alice", "conn-p-2", now.AddSeconds(5));
        if (lastPlayer is not DisconnectedPlayerPresence disconnected)
        {
            Assert.Fail("Expected DisconnectedPlayerPresence.");
            return;
        }
        Assert.Equal("DEC1", disconnected.RoomCode);
        Assert.Equal("sid-alice", disconnected.PlayerSessionId);
        Assert.Equal(0, disconnected.ActivePlayerCount);
        Assert.False(player.IsConnected);
    }

    [Fact]
    public void LifecycleDecisions_DecideLinkClaimedPlayer_LinksUnboundGuestAndPreservesExistingUser()
    {
        DateTimeOffset now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);
        RoomRuntimeState state = new("LNK1", Guid.NewGuid(), "Host", "hash", 3);
        state.PlayersBySessionId["sid-guest"] = new RoomPlayerState
        {
            PlayerSessionId = "sid-guest",
            PublicPlayerId = Guid.NewGuid(),
            DisplayName = "GuestPlayer",
            LastSeenUtc = now,
            IsConnected = true
        };

        Guid firstUser = Guid.NewGuid();
        LinkClaimedPlayerOutcome firstOutcome = LifecycleDecisions.DecideLinkClaimedPlayer(state, "sid-guest", firstUser);
        if (firstOutcome is not ClaimedPlayerUpdated updated)
        {
            Assert.Fail("Expected ClaimedPlayerUpdated.");
            return;
        }
        Assert.Equal(1, updated.ActivePlayerCount);
        Assert.Equal(firstUser, state.PlayersBySessionId["sid-guest"].UserId);

        // Second claim does not overwrite UserId and returns NoOp
        LinkClaimedPlayerOutcome secondOutcome = LifecycleDecisions.DecideLinkClaimedPlayer(state, "sid-guest", Guid.NewGuid());
        Assert.True(secondOutcome is ClaimedPlayerNoOp);
        Assert.Equal(firstUser, state.PlayersBySessionId["sid-guest"].UserId);
    }

    [Fact]
    public void LifecycleDecisions_DecideFinishGame_TransitionsLobbyAndSummaryToFinished_AndRejectsAlreadyFinished()
    {
        Guid hostId = Guid.NewGuid();
        string hostToken = SecurityGuards.GenerateHostToken();
        RoomRuntimeState lobby = new("LOB0", hostId, "Host", SecurityGuards.HashHostToken(hostToken), 2);
        LifecycleDecisions.DecideFinishGame(lobby, hostId, hostToken, allowAutoAdvance: false);
        Assert.Equal(RoomStatus.Finished, lobby.Status);
        Assert.Throws<InvalidOperationException>(() =>
            LifecycleDecisions.DecideFinishGame(lobby, hostId, hostToken, allowAutoAdvance: false));

        RoomRuntimeState state = new("FIN1", hostId, "Host", SecurityGuards.HashHostToken(hostToken), 2);
        state.HydrateRecoveredStatus(RoomStatus.RoundSummary);
        state.CurrentGameRoundNumber = 1;
        state.PlayersBySessionId["sid-1"] = new RoomPlayerState
        {
            PlayerSessionId = "sid-1",
            PublicPlayerId = Guid.NewGuid(),
            DisplayName = "Winner",
            LastSeenUtc = DateTimeOffset.UtcNow,
            CurrentRoundScore = 400
        };

        FinishGameDispatch dispatch = LifecycleDecisions.DecideFinishGame(state, hostId, hostToken, allowAutoAdvance: false);
        Assert.Equal("FIN1", dispatch.RoomCode);
        Assert.Equal(RoomStatus.Finished, state.Status);
        Assert.Equal(400, state.PlayersBySessionId["sid-1"].TotalScore);
        Assert.Single(dispatch.FinalLeaderboard);
    }

    [Fact]
    public void LifecycleCollaborators_KeepRoleSegregatedConstructorBoundaries()
    {
        Type[] presenceDeps = typeof(ConnectionPresenceService)
            .GetConstructors()
            .Single()
            .GetParameters()
            .Select(p => p.ParameterType)
            .ToArray();
        Assert.Equal(
            [typeof(ConnectionBindingRegistry), typeof(IGrainFactory)],
            presenceDeps);

        Type[] lifecycleDeps = typeof(RoomLifecycleService)
            .GetConstructors()
            .Single()
            .GetParameters()
            .Select(p => p.ParameterType)
            .ToArray();
        Assert.Contains(typeof(IGrainFactory), lifecycleDeps);
        Assert.Contains(typeof(ConnectionPresenceService), lifecycleDeps);
        Assert.Contains(typeof(IRoomCreationStore), lifecycleDeps);
        Assert.Contains(typeof(IRoomLifecycleStore), lifecycleDeps);
        Assert.DoesNotContain(typeof(IRoomMembershipStore), lifecycleDeps);
        Assert.DoesNotContain(typeof(IRoomRosterReader), lifecycleDeps);
        Assert.DoesNotContain(typeof(IPlayerPresenceStore), lifecycleDeps);

        Type[] membershipDeps = typeof(RoomMembershipService)
            .GetConstructors()
            .Single()
            .GetParameters()
            .Select(p => p.ParameterType)
            .ToArray();
        Assert.Contains(typeof(IGrainFactory), membershipDeps);
        Assert.Contains(typeof(ConnectionPresenceService), membershipDeps);
        Assert.Contains(typeof(IRoomMembershipStore), membershipDeps);
        Assert.Contains(typeof(IRoomRosterReader), membershipDeps);
        Assert.DoesNotContain(typeof(IRoomCreationStore), membershipDeps);
        Assert.DoesNotContain(typeof(IRoomLifecycleStore), membershipDeps);
        Assert.DoesNotContain(typeof(IPlayerPresenceStore), membershipDeps);
    }

    [Fact]
    public async Task ConnectionPresenceService_UnbindsPriorRoomWhenConnectionRejoinsAnotherRoom()
    {
        (EngineTestHarness harness, FakeHubContext hub, _, _) = EngineTestHarness.CreateStrictHarness(fixture.DataSource!);
        using (harness)
        {
            CreateRoomResultDto roomA = await harness.Lifecycle.CreateRoomAsync(Guid.NewGuid(), "Host A", 2, "conn-host-a");
            CreateRoomResultDto roomB = await harness.Lifecycle.CreateRoomAsync(Guid.NewGuid(), "Host B", 2, "conn-host-b");

            string sid = Guid.NewGuid().ToString("D").ToLowerInvariant();
            await harness.Membership.JoinRoomAsPlayerAsync(roomA.RoomCode, sid, null, "SwitchPlayer", "conn-shared");
            await harness.Membership.JoinRoomAsPlayerAsync(roomB.RoomCode, sid, null, "SwitchPlayer", "conn-shared");

            Assert.True(harness.TryGetRoomState(roomA.RoomCode, out RoomRuntimeState? stateA));
            Assert.True(harness.TryGetRoomState(roomB.RoomCode, out RoomRuntimeState? stateB));
            Assert.Equal(0, stateA!.ActiveConnectedPlayerCount());
            Assert.Equal(1, stateB!.ActiveConnectedPlayerCount());
            Assert.Equal(roomB.RoomCode, harness.ConnectionBindings.Connections["conn-shared"].RoomCode);
            Assert.Contains(
                hub.GetByMethod("RoomRosterUpdated"),
                b => b.Target.Contains(roomA.RoomCode, StringComparison.Ordinal) && Equals(b.Args[0], 0));
        }
    }

    [Fact]
    public async Task RoomGrain_OnActivateAsync_HydratesStateFromEventStreamOnColdSilo()
    {
        ManualTimeProvider time = new(new DateTimeOffset(2026, 12, 14, 16, 0, 0, TimeSpan.Zero));
        if (fixture.DataSource is null) return;
        PostgresStoreBundle stores = new(fixture.DataSource);
        await stores.SeedTracksAsync(
        [
            new SelectedTrack(Guid.NewGuid(), "Lifecycle Track", "Lifecycle Track", "Lifecycle Artist", null, "local", "/media/lc", 0, 60000)
        ]);
        using RoomEventPersistenceHostedService eventSink = new(stores.RoomEvents, stores.Projector);
        await eventSink.StartAsync(CancellationToken.None);

        Guid hostId = Guid.NewGuid();
        string roomCode;
        using (EngineTestHarness node1 = stores.CreateHarness(new FakeHubContext(), time, "node-1", roomEventSink: eventSink))
        {
            CreateRoomResultDto created = await node1.Lifecycle.CreateRoomAsync(hostId, "Host", 2, "conn-host");
            roomCode = created.RoomCode;
            await node1.Membership.JoinRoomAsPlayerAsync(roomCode, Guid.NewGuid().ToString("D"), null, "ColdHydratedPlayer", "conn-p1");
            await eventSink.DrainAsync(CancellationToken.None);
        }

        using EngineTestHarness node2 = stores.CreateHarness(new FakeHubContext(), time, "node-2");
        Assert.False(node2.ActiveRooms.IsActive(roomCode));
        Assert.False(node2.TryGetRoomState(roomCode, out _));

        RoomPlayersPageDto? page = await node2.Grains
            .GetGrain<IRoomGrain>(roomCode)
            .GetRoomPlayersPageAsync(hostId, page: 1, pageSize: 10);

        Assert.NotNull(page);
        Assert.True(node2.ActiveRooms.IsActive(roomCode));
        Assert.Equal(1, page!.TotalCount);
        Assert.Equal("ColdHydratedPlayer", page.Players[0].DisplayName);

        await eventSink.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task RoomGrain_SerializesConcurrentPlayerJoinsAndRejectsDuplicates()
    {
        (EngineTestHarness harness, _, _, _) = EngineTestHarness.CreateStrictHarness(fixture.DataSource!);
        using (harness)
        {
            Guid hostId = Guid.NewGuid();
            CreateRoomResultDto room = await harness.Lifecycle.CreateRoomAsync(hostId, "Host", 3, "conn-host");

            Task[] validJoins = Enumerable.Range(1, 10)
                .Select(i => (Task)harness.Membership.JoinRoomAsPlayerAsync(
                    room.RoomCode,
                    Guid.NewGuid().ToString("D"),
                    null,
                    $"GrainPlayer_{i:D2}",
                    $"conn-gp-{i}"))
                .ToArray();

            await Task.WhenAll(validJoins);

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                harness.Membership.JoinRoomAsPlayerAsync(
                    room.RoomCode,
                    Guid.NewGuid().ToString("D"),
                    null,
                    "grainplayer_01",
                    "conn-dup"));

            RoomPlayersPageDto roster = await harness.Membership.GetRoomPlayersPageAsync(room.RoomCode, hostId, page: 1, pageSize: 20);
            Assert.Equal(10, roster.TotalCount);
        }
    }
}
