using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging.Abstractions;
using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Game.Engine;
using Musically.API.Game.Flow;
using Musically.API.Game.Guessing;
using Musically.API.Game.Hosting;
using Musically.API.Game.Lifecycle;
using Musically.API.Game.Moderation;
using Musically.API.Game.Options;
using Musically.API.Game.Playback;
using Musically.API.Game.Queue;
using Musically.API.Game.Recovery;
using Musically.API.Game.Stage;
using Musically.API.Hubs;
using Musically.API.Music;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.RoomState;

namespace Musically.Tests.Infrastructure;

internal sealed record EngineTestHarness(
    RoomRegistry Registry,
    RoomBroadcaster Broadcaster,
    ConnectionPresenceService Presence,
    RoomLifecycleService Lifecycle,
    RoomMembershipService Membership,
    StageDisplayService StageDisplay,
    RoomOptionsService RoomOptions,
    RoomModerationService RoomModeration,
    RoundQueueService RoundQueue,
    GameFlowService Flow,
    PlaybackCoordinator Playback,
    GuessEvaluationService Guessing,
    SummaryAutoAdvanceService AutoAdvance,
    RoomTickProcessor Tick,
    RoomRecoveryService Recovery) : IDisposable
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
        IMusicProviderRegistry? providerRegistry = null,
        IRoomEventStore? roomEventStore = null,
        IRoomEventSink? roomEventSink = null)
    {
        TimeProvider resolvedTime = timeProvider ?? TimeProvider.System;
        RoomRegistry registry = new(ownerInstanceId, roomEventSink);
        RoomBroadcaster broadcaster = new(hubContext);

        ConnectionPresenceService presence = new(
            registry,
            broadcaster,
            playerPresence,
            resolvedTime);

        RoomLifecycleService lifecycle = new(
            registry,
            broadcaster,
            roomCreation,
            roomLifecycle,
            presence,
            resolvedTime,
            providerRegistry);

        RoomMembershipService membership = new(
            registry,
            broadcaster,
            roomMembership,
            roomRoster,
            presence,
            resolvedTime);

        StageDisplayService stageDisplay = new(
            registry,
            broadcaster,
            roomMembership,
            roomRoster,
            roomLifecycle,
            presence,
            resolvedTime);

        RoomOptionsService roomOptions = new(
            registry,
            broadcaster,
            roomLifecycle,
            resolvedTime);

        RoomModerationService roomModeration = new(
            registry,
            broadcaster,
            moderation,
            resolvedTime);

        RoundQueueService roundQueue = new(
            registry,
            broadcaster,
            roundStore,
            resolvedTime,
            providerRegistry);

        GameFlowService flow = new(
            registry,
            broadcaster,
            roundStore,
            resolvedTime,
            providerRegistry);

        PlaybackCoordinator playback = new(
            registry,
            broadcaster,
            flow,
            playbackState,
            resolvedTime);

        GuessEvaluationService guessing = new(
            registry,
            broadcaster,
            solveEventSink,
            resolvedTime);

        SummaryAutoAdvanceService autoAdvance = new(
            flow,
            lifecycle,
            resolvedTime,
            NullLogger<SummaryAutoAdvanceService>.Instance);

        RoomTickProcessor tick = new(
            registry,
            broadcaster,
            flow,
            playback,
            autoAdvance,
            resolvedTime,
            NullLogger<RoomTickProcessor>.Instance);

        RoomRecoveryService recovery = new(
            registry,
            broadcaster,
            roomLifecycle,
            roomRecovery,
            resolvedTime,
            NullLogger<RoomRecoveryService>.Instance,
            roomEventStore);

        return new EngineTestHarness(
            registry,
            broadcaster,
            presence,
            lifecycle,
            membership,
            stageDisplay,
            roomOptions,
            roomModeration,
            roundQueue,
            flow,
            playback,
            guessing,
            autoAdvance,
            tick,
            recovery);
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

    public void Dispose() => Registry.Dispose();
}
