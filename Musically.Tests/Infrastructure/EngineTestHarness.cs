using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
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
    IHost OrleansHost,
    IGrainFactory Grains,
    ConnectionBindingRegistry ConnectionBindings,
    ActiveRoomRegistry ActiveRooms,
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
    private static int _nextPort = 41000;
    private static readonly Lock PortLock = new();

    public static (int SiloPort, int GatewayPort) AllocateOrleansPortPair()
    {
        lock (PortLock)
        {
            return (AllocateFreePortUnsafe(), AllocateFreePortUnsafe());
        }
    }

    private static int AllocateFreePortUnsafe()
    {
        for (int attempt = 0; attempt < 200; attempt++)
        {
            int candidate = _nextPort;
            _nextPort = _nextPort >= 58000 ? 41000 : _nextPort + 1;
            try
            {
                using TcpListener probe = new(IPAddress.Loopback, candidate);
                probe.Start();
                probe.Stop();
                return candidate;
            }
            catch (SocketException)
            {
                // Port currently bound; try next candidate.
            }
        }

        throw new InvalidOperationException("Unable to allocate an ephemeral loopback port for Orleans test silo.");
    }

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
        ConnectionBindingRegistry connectionBindings = new();
        ActiveRoomRegistry activeRooms = new();
        RoomRegistry registry = new(ownerInstanceId, roomEventSink, connectionBindings);
        RoomBroadcaster broadcaster = new(hubContext);

        HostApplicationBuilder hostBuilder = Host.CreateApplicationBuilder();
        hostBuilder.Services.AddLogging(logging => logging.ClearProviders());
        hostBuilder.Services.AddSingleton(resolvedTime);
        hostBuilder.Services.AddSingleton(connectionBindings);
        hostBuilder.Services.AddSingleton(activeRooms);
        hostBuilder.Services.AddSingleton(registry);
        hostBuilder.Services.AddSingleton(broadcaster);
        hostBuilder.Services.AddSingleton(roomCreation);
        hostBuilder.Services.AddSingleton(roomMembership);
        hostBuilder.Services.AddSingleton(roomRoster);
        hostBuilder.Services.AddSingleton(roundStore);
        hostBuilder.Services.AddSingleton(playbackState);
        hostBuilder.Services.AddSingleton(roomLifecycle);
        hostBuilder.Services.AddSingleton(moderation);
        hostBuilder.Services.AddSingleton(playerPresence);
        hostBuilder.Services.AddSingleton(roomRecovery);
        hostBuilder.Services.AddSingleton(solveEventSink);
        if (providerRegistry is not null)
        {
            hostBuilder.Services.AddSingleton(providerRegistry);
        }
        if (roomEventStore is not null)
        {
            hostBuilder.Services.AddSingleton(roomEventStore);
        }
        if (roomEventSink is not null)
        {
            hostBuilder.Services.AddSingleton(roomEventSink);
        }

        (int siloPort, int gatewayPort) = AllocateOrleansPortPair();
        hostBuilder.UseOrleans(silo =>
            silo.UseLocalhostClustering(
                siloPort,
                gatewayPort,
                serviceId: "musically-test-silo",
                clusterId: $"test-{Guid.NewGuid():N}"));

        IHost orleansHost = hostBuilder.Build();
        orleansHost.StartAsync().GetAwaiter().GetResult();
        IGrainFactory grains = orleansHost.Services.GetRequiredService<IGrainFactory>();

        ConnectionPresenceService presence = new(
            connectionBindings,
            grains);

        RoomLifecycleService lifecycle = new(
            registry,
            activeRooms,
            grains,
            roomCreation,
            roomLifecycle,
            presence,
            resolvedTime,
            providerRegistry);

        RoomMembershipService membership = new(
            registry,
            activeRooms,
            grains,
            roomMembership,
            roomRoster,
            presence);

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
            orleansHost,
            grains,
            connectionBindings,
            activeRooms,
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

    public void Dispose()
    {
        try
        {
            OrleansHost.StopAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
        }
        finally
        {
            OrleansHost.Dispose();
            Registry.Dispose();
        }
    }
}
