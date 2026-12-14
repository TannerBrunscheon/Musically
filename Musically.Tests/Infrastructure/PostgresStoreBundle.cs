using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging.Abstractions;
using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Hubs;
using Musically.API.Music;
using Musically.API.Persistence.Projectors;
using Musically.API.Persistence.Projectors.Postgres;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.Rooms.Postgres;
using Musically.API.Persistence.RoomState;
using Musically.API.Persistence.RoomState.Postgres;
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
        RoomEvents = new PostgresRoomEventStore(dataSource);
        Projector = new RoomEventRelationalProjector(
            new PostgresRoomEventProjectorBackend(dataSource),
            RoundStore,
            PlaybackState,
            RoomLifecycle,
            Moderation,
            PlayerPresence,
            NullLogger<RoomEventRelationalProjector>.Instance);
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
    public PostgresRoomEventStore RoomEvents { get; }
    public IRoomEventRelationalProjector Projector { get; }

    public EngineTestHarness CreateHarness(
        IHubContext<GameHub, IGameClient> hubContext,
        TimeProvider? timeProvider = null,
        string ownerInstanceId = "pg-node-test-1",
        IMusicProviderRegistry? providerRegistry = null,
        IRoomEventStore? roomEventStore = null,
        IRoomEventSink? roomEventSink = null) =>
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
            hubContext,
            timeProvider,
            ownerInstanceId,
            providerRegistry,
            roomEventStore ?? RoomEvents,
            roomEventSink ?? new RoomEventPersistenceHostedService(
                roomEventStore ?? RoomEvents,
                Projector));
}
