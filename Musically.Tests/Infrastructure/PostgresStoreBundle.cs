using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging.Abstractions;
using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Hubs;
using Musically.API.Music;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.RoomState;
using Npgsql;

namespace Musically.Tests.Infrastructure;

internal sealed class PostgresStoreBundle
{
    public PostgresStoreBundle(NpgsqlDataSource dataSource)
    {
        RoomCreation = new PostgresRoomCreationStore(dataSource);
        RoomMembership = new PostgresRoomMembershipStore(dataSource);
        RoomRoster = new PostgresRoomRosterReader(dataSource);
        RoundStore = new PostgresRoundStore(dataSource);
        PlaybackState = new PostgresPlaybackStateStore(dataSource);
        RoomLifecycle = new PostgresRoomLifecycleStore(dataSource);
        Moderation = new PostgresModerationStore(dataSource);
        PlayerPresence = new PostgresPlayerPresenceStore(dataSource);
        RoomRecovery = new PostgresRoomRecoveryStore(dataSource);
    }

    public PostgresRoomCreationStore RoomCreation { get; }
    public PostgresRoomMembershipStore RoomMembership { get; }
    public PostgresRoomRosterReader RoomRoster { get; }
    public PostgresRoundStore RoundStore { get; }
    public PostgresPlaybackStateStore PlaybackState { get; }
    public PostgresRoomLifecycleStore RoomLifecycle { get; }
    public PostgresModerationStore Moderation { get; }
    public PostgresPlayerPresenceStore PlayerPresence { get; }
    public PostgresRoomRecoveryStore RoomRecovery { get; }

    public EngineTestHarness CreateHarness(
        ISolveEventSink solveEventSink,
        IHubContext<GameHub, IGameClient> hubContext,
        TimeProvider? timeProvider = null,
        string ownerInstanceId = "pg-node-test-1",
        IMusicProviderRegistry? providerRegistry = null) =>
        EngineTestHarness.Create(
            RoomCreation,
            RoomMembership,
            RoomRoster,
            RoundStore,
            PlaybackState,
            RoomLifecycle,
            Moderation,
            PlayerPresence,
            RoomRecovery,
            solveEventSink,
            hubContext,
            timeProvider,
            ownerInstanceId,
            providerRegistry);

    public RoomEngineService CreateEngine(
        ISolveEventSink solveEventSink,
        IHubContext<GameHub, IGameClient> hubContext,
        TimeProvider? timeProvider = null,
        string ownerInstanceId = "pg-node-test-1",
        IMusicProviderRegistry? providerRegistry = null) =>
        CreateHarness(solveEventSink, hubContext, timeProvider, ownerInstanceId, providerRegistry).Engine;
}
