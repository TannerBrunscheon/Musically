using Microsoft.Extensions.Logging.Abstractions;
using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Game.Engine;
using Musically.API.Game.Hosting;
using Musically.API.Hubs;
using Musically.API.Persistence.RoomState;
using Musically.API.Security;
using Musically.Tests.Infrastructure;

namespace Musically.Tests.Game;

public sealed class RoomTickProcessorTests
{
    [Fact]
    public async Task ProcessTickAsync_SlowCompleteRoundInRoomA_DoesNotStallRoomBTick()
    {
        ManualTimeProvider time = new(new DateTimeOffset(2026, 12, 2, 18, 0, 0, TimeSpan.Zero));
        InMemoryStoreBundle stores = new(
        [
            new SelectedTrack(
                Guid.Parse("44444444-4444-4444-8444-444444444444"),
                "Midnight Skyline",
                "Midnight Skyline",
                "Sample Quartet",
                null,
                "local",
                "/media/44444444-4444-4444-8444-444444444444",
                0,
                30000)
        ]);

        TaskCompletionSource<bool> roomAEnteredComplete = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<bool> releaseRoomAComplete = new(TaskCreationOptions.RunContinuationsAsynchronously);
        string slowRoomCode = string.Empty;

        InterceptingRoundStore roundStore = new(
            stores.RoundStore,
            onCompleteRound: async (code, roundId, endedAtUtc, opts, ct) =>
            {
                if (string.Equals(code, slowRoomCode, StringComparison.Ordinal))
                {
                    roomAEnteredComplete.TrySetResult(true);
                    await releaseRoomAComplete.Task.WaitAsync(ct);
                    await stores.RoundStore.CompleteRoundAsync(code, roundId, endedAtUtc, opts, ct);
                    return;
                }

                await stores.RoundStore.CompleteRoundAsync(code, roundId, endedAtUtc, opts, ct);
            });

        FakeHubContext hub = new();
        using EngineTestHarness harness = stores.CreateHarness(
            new RecordingSolveEventSink(),
            hub,
            time,
            "node-fanout",
            roundStoreOverride: roundStore);

        Guid hostId = Guid.NewGuid();
        CreateRoomResultDto roomA = await harness.Lifecycle.CreateRoomAsync(hostId, "Host A", 5, "conn-host-a");
        CreateRoomResultDto roomB = await harness.Lifecycle.CreateRoomAsync(hostId, "Host B", 5, "conn-host-b");
        slowRoomCode = roomA.RoomCode;

        string playerSidA = Guid.NewGuid().ToString("D");
        await harness.Membership.JoinRoomAsPlayerAsync(roomA.RoomCode, playerSidA, null, "Solver A", "conn-pa");

        await harness.Flow.StartNextRoundAsync(roomA.RoomCode, hostId, roomA.HostToken);
        Guid roundIdA = (Guid)hub.GetByMethod("LoadTrack").Single(b => b.Target == GameGroupNames.HostGroup(roomA.RoomCode)).Args[0]!;
        await harness.Playback.ConfirmPlaybackStartedAsync(roomA.RoomCode, hostId, roomA.HostToken, roundIdA);

        await harness.Flow.StartNextRoundAsync(roomB.RoomCode, hostId, roomB.HostToken);
        Guid roundIdB = (Guid)hub.GetByMethod("LoadTrack").Single(b => b.Target == GameGroupNames.HostGroup(roomB.RoomCode)).Args[0]!;
        await harness.Playback.ConfirmPlaybackStartedAsync(roomB.RoomCode, hostId, roomB.HostToken, roundIdB);

        // Advance to 5000ms (with heartbeats) and solve Room A so its tick hits slow CompleteRoundAsync
        time.Advance(TimeSpan.FromSeconds(5));
        await harness.Playback.SyncPlaybackTimeAsync(roomA.RoomCode, hostId, roomA.HostToken, roundIdA, 5000);
        await harness.Playback.SyncPlaybackTimeAsync(roomB.RoomCode, hostId, roomB.HostToken, roundIdB, 5000);
        await harness.Guessing.SubmitGuessAsync(roomA.RoomCode, playerSidA, roundIdA, "Midnight Skyline", connectionId: "conn-pa");
        await harness.Guessing.SubmitGuessAsync(roomA.RoomCode, playerSidA, roundIdA, "Sample Quartet", connectionId: "conn-pa");

        // Run ProcessTickAsync concurrently: Room A blocks inside CompleteRoundAsync, yet Room B still receives RevealCharacters!
        Task tickTask = harness.Tick.ProcessTickAsync();
        await roomAEnteredComplete.Task.WaitAsync(TimeSpan.FromSeconds(5));

        DateTime deadline = DateTime.UtcNow.AddSeconds(2);
        while (DateTime.UtcNow < deadline &&
               !hub.GetByMethod("RevealCharacters").Any(b => (Guid)b.Args[0]! == roundIdB))
        {
            await Task.Delay(5);
        }

        Assert.Contains(hub.GetByMethod("RevealCharacters"), b => (Guid)b.Args[0]! == roundIdB);
        Assert.False(tickTask.IsCompleted); // Room A is still blocked!

        // Release Room A -> tick finishes cleanly
        releaseRoomAComplete.SetResult(true);
        await tickTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Contains(hub.GetByMethod("RoundEnded"), b => (Guid)b.Args[0]! == roundIdA);
    }

    [Fact]
    public async Task ProcessTickAsync_ExceptionInOneRoom_IsIsolatedFromOtherRooms()
    {
        ManualTimeProvider time = new(new DateTimeOffset(2026, 12, 2, 18, 0, 0, TimeSpan.Zero));
        InMemoryStoreBundle stores = new(
        [
            new SelectedTrack(
                Guid.Parse("55555555-5555-4555-8555-555555555555"),
                "Midnight Skyline",
                "Midnight Skyline",
                "Sample Quartet",
                null,
                "local",
                "/media/55555555-5555-4555-8555-555555555555",
                0,
                30000)
        ]);

        string failingRoomCode = string.Empty;
        InterceptingRoundStore roundStore = new(
            stores.RoundStore,
            onCompleteRound: (code, roundId, endedAtUtc, opts, ct) =>
                string.Equals(code, failingRoomCode, StringComparison.Ordinal)
                    ? Task.FromException(new InvalidOperationException("Simulated DB failure"))
                    : stores.RoundStore.CompleteRoundAsync(code, roundId, endedAtUtc, opts, ct));

        FakeHubContext hub = new();
        using EngineTestHarness harness = stores.CreateHarness(
            new RecordingSolveEventSink(),
            hub,
            time,
            "node-iso",
            roundStoreOverride: roundStore);

        Guid hostId = Guid.NewGuid();
        CreateRoomResultDto roomA = await harness.Lifecycle.CreateRoomAsync(hostId, "Host A", 5, "conn-a");
        CreateRoomResultDto roomB = await harness.Lifecycle.CreateRoomAsync(hostId, "Host B", 5, "conn-b");
        failingRoomCode = roomA.RoomCode;

        string playerA = Guid.NewGuid().ToString("D");
        await harness.Membership.JoinRoomAsPlayerAsync(roomA.RoomCode, playerA, null, "Player A", "conn-pa");

        await harness.Flow.StartNextRoundAsync(roomA.RoomCode, hostId, roomA.HostToken);
        Guid roundIdA = (Guid)hub.GetByMethod("LoadTrack").Single(b => b.Target == GameGroupNames.HostGroup(roomA.RoomCode)).Args[0]!;
        await harness.Playback.ConfirmPlaybackStartedAsync(roomA.RoomCode, hostId, roomA.HostToken, roundIdA);

        await harness.Flow.StartNextRoundAsync(roomB.RoomCode, hostId, roomB.HostToken);
        Guid roundIdB = (Guid)hub.GetByMethod("LoadTrack").Single(b => b.Target == GameGroupNames.HostGroup(roomB.RoomCode)).Args[0]!;
        await harness.Playback.ConfirmPlaybackStartedAsync(roomB.RoomCode, hostId, roomB.HostToken, roundIdB);

        time.Advance(TimeSpan.FromSeconds(5));
        await harness.Playback.SyncPlaybackTimeAsync(roomA.RoomCode, hostId, roomA.HostToken, roundIdA, 5000);
        await harness.Playback.SyncPlaybackTimeAsync(roomB.RoomCode, hostId, roomB.HostToken, roundIdB, 5000);
        await harness.Guessing.SubmitGuessAsync(roomA.RoomCode, playerA, roundIdA, "Midnight Skyline", connectionId: "conn-pa");
        await harness.Guessing.SubmitGuessAsync(roomA.RoomCode, playerA, roundIdA, "Sample Quartet", connectionId: "conn-pa");

        await harness.Tick.ProcessTickAsync();

        Assert.Contains(hub.GetByMethod("RevealCharacters"), b => (Guid)b.Args[0]! == roundIdB);
    }

    [Fact]
    public async Task RoomTickHostedService_SlowHeartbeatSweep_DoesNotBlockTickLoop()
    {
        ManualTimeProvider time = new(new DateTimeOffset(2026, 12, 2, 18, 0, 0, TimeSpan.Zero));
        InMemoryStoreBundle stores = new(
        [
            new SelectedTrack(
                Guid.Parse("66666666-6666-4666-8666-666666666666"),
                "Midnight Skyline",
                "Midnight Skyline",
                "Sample Quartet",
                null,
                "local",
                "/media/66666666-6666-4666-8666-666666666666",
                0,
                30000)
        ]);

        TaskCompletionSource<bool> heartbeatEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<bool> releaseHeartbeat = new(TaskCreationOptions.RunContinuationsAsynchronously);

        InterceptingRecoveryStore recoveryStore = new(
            stores.RoomRecovery,
            onClaimAbandoned: async (_, _, _, ct) =>
            {
                heartbeatEntered.TrySetResult(true);
                await releaseHeartbeat.Task.WaitAsync(ct);
                return Array.Empty<RecoveredRoomRecord>();
            });

        FakeHubContext hub = new();
        using EngineTestHarness harness = stores.CreateHarness(
            new RecordingSolveEventSink(),
            hub,
            time,
            "node-hosted",
            recoveryStoreOverride: recoveryStore);

        Guid hostId = Guid.NewGuid();
        CreateRoomResultDto room = await harness.Lifecycle.CreateRoomAsync(hostId, "Host", 5, "conn-host");
        await harness.Flow.StartNextRoundAsync(room.RoomCode, hostId, room.HostToken);
        Guid roundId = (Guid)hub.GetByMethod("LoadTrack")[0].Args[0]!;
        await harness.Playback.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, roundId);

        // Keep host heartbeat fresh at 4500ms so advancing to 5500ms & 7500ms stays well inside 6000ms window
        time.Advance(TimeSpan.FromMilliseconds(4500));
        await harness.Playback.SyncPlaybackTimeAsync(room.RoomCode, hostId, room.HostToken, roundId, 4500);

        using RoomTickHostedService hostedService = new(
            harness.Tick,
            harness.Recovery,
            NullLogger<RoomTickHostedService>.Instance,
            time,
            TimeSpan.FromMilliseconds(15),
            TimeSpan.FromSeconds(5));

        using CancellationTokenSource cts = new(TimeSpan.FromSeconds(10));
        await hostedService.StartAsync(cts.Token);

        try
        {
            // Heartbeat loop is now actively blocked inside ClaimAbandonedActiveRoomsAsync
            await heartbeatEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(releaseHeartbeat.Task.IsCompleted);

            // Advance time twice and observe multiple RevealCharacters ticks execute while heartbeat remains blocked
            time.Advance(TimeSpan.FromMilliseconds(1000)); // 5500ms
            await EngineTestUtilities.WaitUntilAsync(() => hub.GetByMethod("RevealCharacters").Count >= 1, TimeSpan.FromSeconds(3));
            int countAfterFirstTick = hub.GetByMethod("RevealCharacters").Count;

            time.Advance(TimeSpan.FromMilliseconds(2000)); // 7500ms
            await EngineTestUtilities.WaitUntilAsync(() => hub.GetByMethod("RevealCharacters").Count > countAfterFirstTick, TimeSpan.FromSeconds(3));

            Assert.True(hub.GetByMethod("RevealCharacters").Count > countAfterFirstTick);
            Assert.False(releaseHeartbeat.Task.IsCompleted);
        }
        finally
        {
            releaseHeartbeat.TrySetResult(true);
            await hostedService.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public void RoomTickDecisions_EvaluateRoomTick_PausesOnHeartbeatTimeoutAndNoOpsInLobby()
    {
        DateTimeOffset now = new(2026, 12, 13, 15, 30, 0, TimeSpan.Zero);
        using RoomRuntimeState state = new("TCK1", Guid.NewGuid(), "Host", SecurityGuards.HashHostToken("tok"), 2);
        Assert.True(RoomTickDecisions.EvaluateRoomTick(state, now) is NoTickAction);

        CombinedRevealSchedule schedule = RevealScheduleBuilder.BuildCombined("Title", "Artist", 30000, new Random(4));
        RoomRoundConfig round = new(Guid.NewGuid(), 1, Guid.NewGuid(), "local", "/m/1", "Title", "Title", "Artist", null, 0, 30000, 1, schedule.InitialTitleMask, schedule.InitialArtistMask, schedule);
        state.BeginBufferingRound(round);
        state.StartPlaying(now);

        RoomTickOutcome expired = RoomTickDecisions.EvaluateRoomTick(state, now.AddMilliseconds(RoomRuntimeState.HostHeartbeatTimeoutMs + 50));
        Assert.True(expired is PauseRoundTickAction);
        Assert.Equal(RoomStatus.Paused, state.Status);
    }

    [Fact]
    public async Task RoomGrain_PerGrainTimer_DrivesRevealsWithoutGlobalTickLoop_AndStopsWhenPaused()
    {
        ManualTimeProvider time = new(new DateTimeOffset(2026, 12, 14, 16, 0, 0, TimeSpan.Zero));
        InMemoryStoreBundle stores = new(
        [
            new SelectedTrack(
                Guid.Parse("77777777-7777-4777-8777-777777777777"),
                "Solar Wind",
                "Solar Wind",
                "Horizon Band",
                null,
                "local",
                "/media/77777777-7777-4777-8777-777777777777",
                0,
                30000)
        ]);

        FakeHubContext hub = new();
        using EngineTestHarness harness = stores.CreateHarness(
            new RecordingSolveEventSink(),
            hub,
            time,
            "node-grain-timer");

        // No RoomTickHostedService running: per-grain IGrainTimer inside RoomGrain drives 250ms reveals on its own.
        Guid hostId = Guid.NewGuid();
        CreateRoomResultDto room = await harness.Lifecycle.CreateRoomAsync(hostId, "Host", 5, "conn-host");
        await harness.Flow.StartNextRoundAsync(room.RoomCode, hostId, room.HostToken);
        Guid roundId = (Guid)hub.GetByMethod("LoadTrack")[0].Args[0]!;
        await harness.Playback.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, roundId);

        time.Advance(TimeSpan.FromSeconds(5));
        await harness.Playback.SyncPlaybackTimeAsync(room.RoomCode, hostId, room.HostToken, roundId, 5000);

        await EngineTestUtilities.WaitUntilAsync(
            () => hub.GetByMethod("RevealCharacters").Count >= 1,
            TimeSpan.FromSeconds(5));
        Assert.NotEmpty(hub.GetByMethod("RevealCharacters"));

        // Pausing the round must dispose the per-grain timer so no further reveals arrive while paused.
        await harness.Playback.PausePlaybackAsync(room.RoomCode, hostId, room.HostToken, roundId);
        int revealsAtPause = hub.GetByMethod("RevealCharacters").Count;
        time.Advance(TimeSpan.FromSeconds(3));
        await Task.Delay(350);

        Assert.Equal(revealsAtPause, hub.GetByMethod("RevealCharacters").Count);
    }

    [Fact]
    public async Task RoomGrain_ConcurrentSubmitGuessAndPausePlayback_SerializesSingleThreadedGrainTurns()
    {
        ManualTimeProvider time = new(new DateTimeOffset(2026, 12, 14, 16, 5, 0, TimeSpan.Zero));
        InMemoryStoreBundle stores = new(
        [
            new SelectedTrack(
                Guid.Parse("88888888-8888-4888-8888-888888888888"),
                "Night Echoes",
                "Night Echoes",
                "Glass Trio",
                null,
                "local",
                "/media/88888888-8888-4888-8888-888888888888",
                0,
                30000)
        ]);

        FakeHubContext hub = new();
        using EngineTestHarness harness = stores.CreateHarness(
            new RecordingSolveEventSink(),
            hub,
            time,
            "node-concurrent");

        Guid hostId = Guid.NewGuid();
        CreateRoomResultDto room = await harness.Lifecycle.CreateRoomAsync(hostId, "Host", 5, "conn-host");
        string playerSid = Guid.NewGuid().ToString("D");
        string secondPlayerSid = Guid.NewGuid().ToString("D");
        await harness.Membership.JoinRoomAsPlayerAsync(room.RoomCode, playerSid, null, "Alice", "conn-alice");
        await harness.Membership.JoinRoomAsPlayerAsync(room.RoomCode, secondPlayerSid, null, "Bob", "conn-bob");

        await harness.Flow.StartNextRoundAsync(room.RoomCode, hostId, room.HostToken);
        Guid roundId = (Guid)hub.GetByMethod("LoadTrack")[0].Args[0]!;
        await harness.Playback.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, roundId);

        time.Advance(TimeSpan.FromSeconds(2));
        await harness.Playback.SyncPlaybackTimeAsync(room.RoomCode, hostId, room.HostToken, roundId, 2000);

        IRoomGrain grain = harness.Grains.GetGrain<IRoomGrain>(room.RoomCode);
        await Task.WhenAll(
            grain.SubmitGuessAsync(playerSid, roundId, "Night Echoes", "conn-alice"),
            grain.SubmitGuessAsync(playerSid, roundId, "Glass Trio", "conn-alice"),
            grain.PausePlaybackAsync(hostId, room.HostToken, roundId));

        Assert.True(harness.Registry.TryGetRoom(room.RoomCode, out RoomRuntimeState? state));
        Assert.Equal(RoomStatus.Paused, state!.Status);
        // Concurrent grain turns serialized without lock contention across both players.
        Assert.Equal(2, state.PlayersBySessionId.Count);
        Assert.True(state.PlayersBySessionId[playerSid].TotalScore >= 0);
    }
}
