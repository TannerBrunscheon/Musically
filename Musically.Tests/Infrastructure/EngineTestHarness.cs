using System.Collections.Concurrent;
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
using Musically.API.Game.Events;
using Musically.API.Game.Grains;
using Musically.API.Game.Shared;
using Musically.API.Gateways;
using Musically.API.Hubs;
using Musically.API.Music;
using Musically.API.Persistence.Projectors;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.RoomState;
using Musically.API.Persistence.Shared;

namespace Musically.Tests.Infrastructure;

internal sealed record EngineTestHarness(
    IHost OrleansHost,
    IGrainFactory Grains,
    ConnectionBindingRegistry ConnectionBindings,
    ActiveRoomRegistry ActiveRooms,
    RoomBroadcaster Broadcaster,
    ConnectionPresenceService Presence,
    RoomLifecycleService Lifecycle,
    RoomMembershipService Membership,
    StageDisplayService StageDisplay,
    EngineTestHarness.TestModerationClient RoomModeration,
    RoundQueueService RoundQueue,
    GameFlowService Flow,
    PlaybackCoordinator Playback,
    EngineTestHarness.TestGuessingClient Guessing,
    RoomRecoveryService Recovery,
    RoomReplayService Replay,
    IRoundStore RoundStore,
    IMusicProviderRegistry? ProviderRegistry,
    EngineTestHarness.TestRoomStateObserver StateObserver,
    IRoomEventSink? RoomEventSink = null) : IDisposable
{
    private static int _nextPort = 41000;
    private static readonly Lock PortLock = new();

    public sealed class TestModerationClient(IGrainFactory grains)
    {
        public Task<ModerationRosterPageDto> GetModerationRosterAsync(
            string roomCode, Guid hostUserId, string hostToken, string? search = null, int page = 1, int pageSize = 20, CancellationToken cancellationToken = default) =>
            grains.GetGrain<IRoomGrain>(RoomInputGuards.ValidateRoomCodeOrThrow(roomCode))
                .GetModerationRosterAsync(hostUserId, hostToken, search, page, pageSize);

        public Task<ModerationPlayerDto> AdjustPlayerScoreAsync(
            string roomCode, Guid hostUserId, string hostToken, Guid playerId, int gameRoundNumber, int deltaPoints, string? reason = null, CancellationToken cancellationToken = default) =>
            grains.GetGrain<IRoomGrain>(RoomInputGuards.ValidateRoomCodeOrThrow(roomCode))
                .AdjustPlayerScoreAsync(hostUserId, hostToken, playerId, gameRoundNumber, deltaPoints, reason);

        public Task KickPlayerAsync(
            string roomCode, Guid hostUserId, string hostToken, Guid playerId, string? reason = null, CancellationToken cancellationToken = default) =>
            grains.GetGrain<IRoomGrain>(RoomInputGuards.ValidateRoomCodeOrThrow(roomCode))
                .KickPlayerAsync(hostUserId, hostToken, playerId, reason);
    }

    public sealed class TestGuessingClient(IGrainFactory grains)
    {
        public Task SubmitGuessAsync(
            string roomCode, string playerSessionId, Guid roundId, string guessText, IGameClient? caller = null, string? connectionId = null, CancellationToken cancellationToken = default)
        {
            _ = caller;
            _ = cancellationToken;
            string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
            string normalizedSid = RoomInputGuards.ValidatePlayerSessionIdOrThrow(playerSessionId);
            string targetConnectionId = connectionId
                ?? throw new ArgumentException("connectionId must be provided.", nameof(connectionId));
            return grains.GetGrain<IRoomGrain>(normalizedCode)
                .SubmitGuessAsync(normalizedSid, roundId, guessText, targetConnectionId);
        }
    }

    public sealed class TestRoomStateObserver : IRoomRuntimeObserver
    {
        private readonly ConcurrentDictionary<string, RoomRuntimeState> _rooms = new(StringComparer.Ordinal);

        public void OnRoomStateAttached(RoomRuntimeState state) =>
            _rooms[state.RoomCode] = state;

        public void OnRoomStateDetached(string roomCode) =>
            _rooms.TryRemove(roomCode, out _);

        public bool TryGetRoom(string roomCode, out RoomRuntimeState? state)
        {
            string normalized = RoomDomainRules.NormalizeRoomCode(roomCode);
            return _rooms.TryGetValue(normalized, out state);
        }
    }

    public bool TryGetRoomState(string roomCode, out RoomRuntimeState? state) =>
        StateObserver.TryGetRoom(roomCode, out state);

    public Task StartNextRoundWithStageAsync(string roomCode, Guid hostUserId, string hostToken, CancellationToken cancellationToken = default)
    {
        if (TryGetRoomState(roomCode, out RoomRuntimeState? state) &&
            state is not null &&
            state.CurrentGameRoundNumber == 0 &&
            state.DisplayConnectionIds.Count == 0)
        {
            state.DisplayConnectionIds.Add("conn-stage-test");
        }

        return Flow.StartNextRoundAsync(roomCode, hostUserId, hostToken, cancellationToken);
    }

    public Task DrainEventSinkAsync(CancellationToken cancellationToken = default) =>
        RoomEventSink?.DrainAsync(cancellationToken) ?? Task.CompletedTask;

    public async Task ProcessTickAsync()
    {
        IReadOnlyList<string> roomCodes = ActiveRooms.GetActiveRoomCodes();
        if (roomCodes.Count == 0)
        {
            return;
        }

        await Task.WhenAll(roomCodes.Select(ProcessSingleRoomTickAsync));
    }

    private async Task ProcessSingleRoomTickAsync(string roomCode)
    {
        try
        {
            IRoomGrain grain = Grains.GetGrain<IRoomGrain>(roomCode);
            GrainTickStepResult step = await grain.RunTickStepAsync();
            if (step is { RequiresAutoAdvanceStart: true, AutoAdvancePrep: { } prep })
            {
                await RoomGrainRoundHandler.ExecuteExternalAutoAdvanceAsync(
                    grain,
                    new RoundTrackPreparationGateway(RoundStore, ProviderRegistry),
                    roomCode,
                    step.AutoAdvanceHostUserId,
                    prep,
                    NullLogger.Instance);
            }
        }
        catch
        {
            // Keep per-room harness tick isolation aligned with per-grain timer execution.
        }
    }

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
        IHubContext<GameHub, IGameClient> hubContext,
        TimeProvider? timeProvider = null,
        string ownerInstanceId = "node-test-1",
        IMusicProviderRegistry? providerRegistry = null,
        IRoomEventStore? roomEventStore = null,
        IRoomEventSink? roomEventSink = null)
    {
        TimeProvider resolvedTime = timeProvider ?? TimeProvider.System;
        GameTimeProvider gameTime = new(resolvedTime);
        ConnectionBindingRegistry connectionBindings = new();
        ActiveRoomRegistry activeRooms = new(ownerInstanceId, roomEventSink);
        RoomBroadcaster broadcaster = new(hubContext);
        TestRoomStateObserver stateObserver = new();

        HostApplicationBuilder hostBuilder = Host.CreateApplicationBuilder();
        hostBuilder.Services.AddLogging(logging => logging.ClearProviders());
        hostBuilder.Services.AddSingleton(gameTime);
        hostBuilder.Services.AddSingleton(connectionBindings);
        hostBuilder.Services.AddSingleton(activeRooms);
        hostBuilder.Services.AddSingleton(broadcaster);
        hostBuilder.Services.AddSingleton<IRoomRuntimeObserver>(stateObserver);
        hostBuilder.Services.AddSingleton(roomCreation);
        hostBuilder.Services.AddSingleton(roomMembership);
        hostBuilder.Services.AddSingleton(roomRoster);
        hostBuilder.Services.AddSingleton(roundStore);
        hostBuilder.Services.AddSingleton(playbackState);
        hostBuilder.Services.AddSingleton(roomLifecycle);
        hostBuilder.Services.AddSingleton(moderation);
        hostBuilder.Services.AddSingleton(playerPresence);
        hostBuilder.Services.AddSingleton(roomRecovery);
        hostBuilder.Services.AddSingleton<IRoundTrackPreparationGateway>(
            new RoundTrackPreparationGateway(roundStore, providerRegistry));
        RoomGrainStorageGateway grainStorageGateway = new(roomLifecycle, roomEventStore);
        hostBuilder.Services.AddSingleton<IRoomHeartbeatGateway>(grainStorageGateway);
        hostBuilder.Services.AddSingleton<IRoomEventReaderGateway>(grainStorageGateway);
        hostBuilder.Services.AddSingleton(RoomLifecycleTimeoutOptions.Default);
        hostBuilder.Services.AddSingleton<RoomGrainLifecycleHandler>();
        hostBuilder.Services.AddSingleton<RoomGrainPlaybackHandler>();
        hostBuilder.Services.AddSingleton<RoomGrainRoundHandler>();
        hostBuilder.Services.AddSingleton<RoomGrainEdgeHandler>();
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
            activeRooms,
            grains,
            roomCreation,
            roomLifecycle,
            presence,
            gameTime,
            providerRegistry);

        RoomMembershipService membership = new(
            activeRooms,
            grains,
            roomMembership,
            roomRoster,
            presence);

        StageDisplayService stageDisplay = new(
            grains,
            presence);

        TestModerationClient roomModeration = new(grains);

        RoundQueueService roundQueue = new(
            grains,
            roundStore,
            providerRegistry);

        GameFlowService flow = new(
            grains,
            roundStore,
            providerRegistry);

        PlaybackCoordinator playback = new(grains);

        TestGuessingClient guessing = new(grains);

        RoomRecoveryService recovery = new(
            grains,
            activeRooms,
            roomRecovery,
            NullLogger<RoomRecoveryService>.Instance);

        RoomReplayService replay = new(
            grains,
            activeRooms,
            roomLifecycle,
            roomEventStore ?? new Musically.API.Persistence.RoomState.InMemory.InMemoryRoomEventStore(
                new Musically.API.Persistence.Shared.InMemoryRoomDatabase()),
            roomEventSink);

        return new EngineTestHarness(
            orleansHost,
            grains,
            connectionBindings,
            activeRooms,
            broadcaster,
            presence,
            lifecycle,
            membership,
            stageDisplay,
            roomModeration,
            roundQueue,
            flow,
            playback,
            guessing,
            recovery,
            replay,
            roundStore,
            providerRegistry,
            stateObserver,
            roomEventSink);
    }

    public static (
        EngineTestHarness Harness,
        FakeHubContext Hub,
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

        FakeHubContext hub = new();
        EngineTestHarness harness = strictStore.CreateHarness(hub, time, "node-test-1");
        return (harness, hub, strictStore, time);
    }

    public async Task DisposeAndDrainAsync(CancellationToken cancellationToken = default)
    {
        // Stop Orleans silo & 250ms tick timer first so no post-drain event can enqueue
        // and collide with a takeover silo's sequence numbers.
        Dispose();
        await DrainEventSinkAsync(cancellationToken);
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
        }
    }
}
