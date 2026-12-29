using System.Collections.Concurrent;
using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Game.Engine;
using Musically.API.Game.Grains;
using Musically.API.Game.Stage;
using Musically.API.Gateways;
using Musically.API.Hubs;
using Musically.API.Security;
using Musically.Tests.Infrastructure;

namespace Musically.Tests.Game;

[Collection(nameof(PostgresPersistenceCollection))]
public sealed class StageDisplayServiceTests(PostgresDatabaseFixture fixture) : IAsyncLifetime
{
    public Task InitializeAsync() =>
        fixture.DataSource is null
            ? Task.CompletedTask
            : TestMigrationRunner.TruncateAllTablesAsync(fixture.DataSource);

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task StageDisplay_TokenAuthRevocationAndZeroSpoilerIsolation_WorkEndToEnd()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        ManualTimeProvider time = new(new DateTimeOffset(2026, 12, 6, 20, 0, 0, TimeSpan.Zero));
        PostgresStoreBundle stores = new(fixture.DataSource);
        await stores.SeedTracksAsync(
        [
            new SelectedTrack(Guid.NewGuid(), "Stage Track 1", "Stage Track 1", "Stage Artist 1", null, "local", "/media/stage-1", 0, 60000),
            new SelectedTrack(Guid.NewGuid(), "Stage Track 2", "Stage Track 2", "Stage Artist 2", null, "local", "/media/stage-2", 0, 60000)
        ]);
        FakeHubContext hub = new();
        using EngineTestHarness harness = stores.CreateHarness(hub, time, "node-stage-1");

        Guid hostId = Guid.NewGuid();
        CreateRoomResultDto created = await harness.Lifecycle.CreateRoomAsync(hostId, "DJ Host", totalRounds: 2, connectionId: "conn-host");
        Assert.False(string.IsNullOrWhiteSpace(created.DisplayToken));

        DisplayTokenResultDto fetched = await harness.Grains
            .GetGrain<IRoomGrain>(created.RoomCode)
            .GetOrRotateDisplayTokenAsync(hostId, created.HostToken, forceRotate: false);
        Assert.Equal(created.DisplayToken, fetched.DisplayToken);

        string aliceSid = Guid.NewGuid().ToString("D");
        await harness.Membership.JoinRoomAsPlayerAsync(created.RoomCode, aliceSid, null, "AliceStage", "conn-alice");

        // Reject invalid display token
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            harness.StageDisplay.JoinRoomAsDisplayAsync(created.RoomCode, "wrong-token", "conn-display-bad"));

        // Valid display joins and gets zero host playback/active-song secrets
        RoomSyncSnapshotDto displayLobbySnap = await harness.StageDisplay.JoinRoomAsDisplayAsync(
            created.RoomCode,
            created.DisplayToken!,
            "conn-display-1");
        Assert.Null(displayLobbySnap.HostPlaybackProvider);
        Assert.Null(displayLobbySnap.HostPlaybackUri);
        Assert.Null(displayLobbySnap.HostStartOffsetMs);
        Assert.Null(displayLobbySnap.HostActiveSong);

        RoomPlayersPageDto displayPage = await harness.StageDisplay.GetStageDisplayPlayersPageAsync(
            created.RoomCode,
            created.DisplayToken!,
            page: 1,
            pageSize: 10);
        Assert.Equal(1, displayPage.TotalCount);
        Assert.Equal("AliceStage", displayPage.Players[0].DisplayName);

        // Start song: LoadTrack and HostSongMetadataUpdated go ONLY to :host, never :display or :players
        await harness.Flow.StartNextRoundAsync(created.RoomCode, hostId, created.HostToken);
        RecordedBroadcast loadBroadcast = Assert.Single(hub.GetByMethod("LoadTrack"));
        Assert.Equal(RoomDomainRules.HostGroup(created.RoomCode), loadBroadcast.Target);

        RecordedBroadcast metaBroadcast = Assert.Single(hub.GetByMethod("HostSongMetadataUpdated"));
        Assert.Equal(RoomDomainRules.HostGroup(created.RoomCode), metaBroadcast.Target);
        HostActiveSongDto hostSong = Assert.IsType<HostActiveSongDto>(metaBroadcast.Args[0]);
        Assert.False(string.IsNullOrWhiteSpace(hostSong.CleanTitle));

        Guid roundId = (Guid)loadBroadcast.Args[0]!;
        await harness.Playback.ConfirmPlaybackStartedAsync(created.RoomCode, hostId, created.HostToken, roundId);

        // RoundStarted reaches :host, :display, :players
        RecordedBroadcast startedBroadcast = Assert.Single(hub.GetByMethod("RoundStarted"));
        Assert.Contains(RoomDomainRules.DisplayGroup(created.RoomCode), startedBroadcast.Target);

        // Host snapshot carries HostActiveSong; Display snapshot never carries HostActiveSong or PlaybackUri
        RoomSyncSnapshotDto displayPlayingSnap = await harness.StageDisplay.JoinRoomAsDisplayAsync(
            created.RoomCode,
            created.DisplayToken!,
            "conn-display-2");
        Assert.Null(displayPlayingSnap.HostPlaybackUri);
        Assert.Null(displayPlayingSnap.HostActiveSong);
        Assert.Equal(RoomStatus.Playing, displayPlayingSnap.Status);

        // Disconnecting a Stage Display does NOT pause the playing room
        await harness.Presence.HandleDisconnectAsync("conn-display-2");
        time.Advance(TimeSpan.FromSeconds(4));
        await harness.ProcessTickAsync();
        Assert.True(harness.TryGetRoomState(created.RoomCode, out RoomRuntimeState? liveState));
        Assert.Equal(RoomStatus.Playing, liveState!.Status);

        // Regenerating display token revokes active display connections & removes from DisplayGroup without interrupting gameplay
        DisplayTokenResultDto rotated = await harness.Grains
            .GetGrain<IRoomGrain>(created.RoomCode)
            .GetOrRotateDisplayTokenAsync(hostId, created.HostToken, forceRotate: true);
        Assert.NotEqual(created.DisplayToken, rotated.DisplayToken);
        Assert.Equal(RoomStatus.Playing, liveState.Status);

        RecordedBroadcast revokedBroadcast = Assert.Single(hub.GetByMethod("DisplayTokenRevoked"));
        Assert.Equal("client:conn-display-1", revokedBroadcast.Target);
        Assert.Contains(
            hub.GroupManager.Operations,
            op => op.Action == "Remove" &&
                  op.ConnectionId == "conn-display-1" &&
                  op.GroupName == RoomDomainRules.DisplayGroup(created.RoomCode));

        // Old token rejected; new token accepted
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            harness.StageDisplay.JoinRoomAsDisplayAsync(created.RoomCode, created.DisplayToken!, "conn-display-old"));
        RoomSyncSnapshotDto newDisplaySnap = await harness.StageDisplay.JoinRoomAsDisplayAsync(
            created.RoomCode,
            rotated.DisplayToken,
            "conn-display-3");
        Assert.Equal(RoomStatus.Playing, newDisplaySnap.Status);
        Assert.Null(newDisplaySnap.HostActiveSong);
    }

    [Fact]
    public void StageDisplayDecisions_DecideGetOrRotateDisplayToken_ReturnsCachedUnlessForced_AndEvictsDisplaysOnRotate()
    {
        Guid hostId = Guid.NewGuid();
        string hostToken = SecurityGuards.GenerateHostToken();
        string initialDisplayToken = SecurityGuards.GenerateHostToken();
        RoomRuntimeState state = new("STG1", hostId, "Host", SecurityGuards.HashHostToken(hostToken), 2)
        {
            DisplayToken = initialDisplayToken,
            DisplayTokenHash = SecurityGuards.HashHostToken(initialDisplayToken)
        };
        state.DisplayConnectionIds.Add("disp-1");

        ConcurrentDictionary<string, ConnectionBinding> connections = new(StringComparer.Ordinal)
        {
            ["disp-1"] = new("STG1", ConnectionRole.Display, null)
        };

        DisplayTokenOutcome cached = StageDisplayDecisions.DecideGetOrRotateDisplayToken(
            state, hostId, hostToken, forceRotate: false);
        if (cached is not ExistingDisplayTokenValid existing)
        {
            Assert.Fail("Expected ExistingDisplayTokenValid.");
            return;
        }
        Assert.Equal(initialDisplayToken, existing.Result.DisplayToken);

        DisplayTokenOutcome rotatedOutcome = StageDisplayDecisions.DecideGetOrRotateDisplayToken(
            state, hostId, hostToken, forceRotate: true);
        if (rotatedOutcome is not RotatedDisplayToken rotated)
        {
            Assert.Fail("Expected RotatedDisplayToken.");
            return;
        }
        Assert.NotEqual(initialDisplayToken, rotated.Result.DisplayToken);
        Assert.Equal(["disp-1"], rotated.RevokedConnectionIds);
        Assert.Empty(state.DisplayConnectionIds);
        foreach (string revokedId in rotated.RevokedConnectionIds)
        {
            connections.TryRemove(revokedId, out _);
        }
        Assert.False(connections.ContainsKey("disp-1"));
    }

    [Fact]
    public async Task StageDisplay_GetDisplayPlayersPage_ServesFromGrainWhenLoaded_AndValidatesToken()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        (EngineTestHarness harness, _, _, _) = EngineTestHarness.CreateStrictHarness(fixture.DataSource);
        using (harness)
        {
            Guid hostId = Guid.NewGuid();
            CreateRoomResultDto room = await harness.Lifecycle.CreateRoomAsync(hostId, "Host", 2, "conn-host");
            string p1 = Guid.NewGuid().ToString("D");
            string p2 = Guid.NewGuid().ToString("D");
            await harness.Membership.JoinRoomAsPlayerAsync(room.RoomCode, p1, null, "Alice", "conn-a");
            await harness.Membership.JoinRoomAsPlayerAsync(room.RoomCode, p2, null, "Bob", "conn-b");

            RoomPlayersPageDto page1 = await harness.StageDisplay.GetStageDisplayPlayersPageAsync(
                room.RoomCode,
                room.DisplayToken!,
                page: 1,
                pageSize: 1);

            Assert.Equal(2, page1.TotalCount);
            Assert.Equal(2, page1.TotalPages);
            Assert.Single(page1.Players);

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                harness.StageDisplay.GetStageDisplayPlayersPageAsync(room.RoomCode, "bad-token"));
        }
    }
}
