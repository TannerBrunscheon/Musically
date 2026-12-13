using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging.Abstractions;
using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Game.Engine;
using Musically.API.Game.Lifecycle;
using Musically.API.Game.Moderation;
using Musically.API.Game.Options;
using Musically.API.Game.Queue;
using Musically.API.Game.Stage;
using Musically.API.Hubs;
using Musically.API.Music;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.RoomState;

namespace Musically.Tests.Infrastructure;

internal sealed record EngineTestHarness(
    RoomRegistry Registry,
    RoomBroadcaster Broadcaster,
    RoomLifecycleService Lifecycle,
    StageDisplayService StageDisplay,
    RoomOptionsService RoomOptions,
    RoomModerationService RoomModeration,
    RoundQueueService RoundQueue,
    RoomEngineService Engine) : IDisposable
{
    public static EngineTestHarness Create(
        IRoomCreationStore roomCreation,
        IRoomMembershipStore roomMembership,
        IRoomRosterReader roomRoster,
        IRoundStore roundStore,
        IPlaybackStateStore playbackState,
        IRoomLifecycleStore roomLifecycle,
        IModerationStore moderation,
        IPlayerPresenceStore playerPresence,
        IRoomRecoveryStore roomRecovery,
        ISolveEventSink solveEventSink,
        IHubContext<GameHub, IGameClient> hubContext,
        TimeProvider? timeProvider = null,
        string ownerInstanceId = "node-test-1",
        IMusicProviderRegistry? providerRegistry = null)
    {
        TimeProvider resolvedTime = timeProvider ?? TimeProvider.System;
        RoomRegistry registry = new(ownerInstanceId);
        RoomBroadcaster broadcaster = new(hubContext);

        RoomLifecycleService lifecycle = new(
            registry,
            broadcaster,
            roomCreation,
            roomMembership,
            roomRoster,
            roomLifecycle,
            playerPresence,
            resolvedTime,
            providerRegistry);

        StageDisplayService stageDisplay = new(
            registry,
            broadcaster,
            roomMembership,
            roomRoster,
            roomLifecycle,
            lifecycle,
            resolvedTime);

        RoomOptionsService roomOptions = new(
            registry,
            broadcaster,
            roomLifecycle,
            resolvedTime);

        RoomModerationService roomModeration = new(
            registry,
            broadcaster,
            moderation);

        RoundQueueService roundQueue = new(
            registry,
            broadcaster,
            roundStore,
            resolvedTime,
            providerRegistry);

        RoomEngineService engine = new(
            registry,
            broadcaster,
            lifecycle,
            roundStore,
            playbackState,
            roomLifecycle,
            playerPresence,
            roomRecovery,
            solveEventSink,
            NullLogger<RoomEngineService>.Instance,
            resolvedTime,
            providerRegistry);

        return new EngineTestHarness(
            registry,
            broadcaster,
            lifecycle,
            stageDisplay,
            roomOptions,
            roomModeration,
            roundQueue,
            engine);
    }

    public static (
        EngineTestHarness Harness,
        FakeHubContext Hub,
        RecordingSolveEventSink Sink,
        StrictHotPathStoreSet Store,
        ManualTimeProvider Time) CreateStrictHarness(
        IEnumerable<SelectedTrack>? tracks = null,
        DateTimeOffset? startTime = null)
    {
        ManualTimeProvider time = new(startTime ?? new DateTimeOffset(2026, 12, 2, 18, 0, 0, TimeSpan.Zero));
        StrictHotPathStoreSet strictStore = new(tracks ??
        [
            new SelectedTrack(
                Guid.Parse("11111111-1111-4111-8111-111111111111"),
                "Midnight Skyline (Radio Edit)",
                "Midnight Skyline",
                "Sample Quartet",
                "https://cdn.musically.test/art/midnight.jpg",
                "local",
                "/media/11111111-1111-4111-8111-111111111111",
                0,
                30000)
        ]);

        RecordingSolveEventSink sink = new();
        FakeHubContext hub = new();
        EngineTestHarness harness = strictStore.CreateHarness(sink, hub, time, "node-test-1");
        return (harness, hub, sink, strictStore, time);
    }

    public void Dispose() => Engine.Dispose();
}
