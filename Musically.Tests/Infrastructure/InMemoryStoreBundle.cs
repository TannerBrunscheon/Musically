using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging.Abstractions;
using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Hubs;
using Musically.API.Music;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.Rooms.InMemory;
using Musically.API.Persistence.RoomState;
using Musically.API.Persistence.RoomState.InMemory;
using Musically.API.Persistence.Shared;

namespace Musically.Tests.Infrastructure;

internal sealed class InMemoryStoreBundle
{
    public InMemoryStoreBundle(IEnumerable<SelectedTrack>? seedTracks = null)
    {
        Database = new InMemoryRoomDatabase(seedTracks);
        RoomCreation = new InMemoryRoomCreationStore(Database);
        RoomMembership = new InMemoryRoomMembershipStore(Database);
        RoomRoster = new InMemoryRoomRosterReader(Database);
        RoundStore = new InMemoryRoundStore(Database);
        PlaybackState = new InMemoryPlaybackStateStore(Database);
        RoomLifecycle = new InMemoryRoomLifecycleStore(Database);
        Moderation = new InMemoryModerationStore(Database);
        PlayerPresence = new InMemoryPlayerPresenceStore(Database);
        RoomRecovery = new InMemoryRoomRecoveryStore();
        RoomEvents = new InMemoryRoomEventStore(Database);
    }

    public InMemoryRoomDatabase Database { get; }
    public IRoomCreationStore RoomCreation { get; }
    public IRoomMembershipStore RoomMembership { get; }
    public IRoomRosterReader RoomRoster { get; }
    public IRoundStore RoundStore { get; }
    public IPlaybackStateStore PlaybackState { get; }
    public IRoomLifecycleStore RoomLifecycle { get; }
    public IModerationStore Moderation { get; }
    public IPlayerPresenceStore PlayerPresence { get; }
    public IRoomRecoveryStore RoomRecovery { get; }
    public IRoomEventStore RoomEvents { get; }

    public EngineTestHarness CreateHarness(
        ISolveEventSink solveEventSink,
        IHubContext<GameHub, IGameClient> hubContext,
        TimeProvider? timeProvider = null,
        string ownerInstanceId = "node-test-1",
        IMusicProviderRegistry? providerRegistry = null,
        IRoundStore? roundStoreOverride = null,
        IRoomRecoveryStore? recoveryStoreOverride = null,
        IRoomEventStore? eventStoreOverride = null,
        IRoomEventSink? roomEventSink = null) =>
        EngineTestHarness.Create(
            RoomCreation,
            RoomMembership,
            RoomRoster,
            roundStoreOverride ?? RoundStore,
            PlaybackState,
            RoomLifecycle,
            Moderation,
            PlayerPresence,
            recoveryStoreOverride ?? RoomRecovery,
            solveEventSink,
            hubContext,
            timeProvider,
            ownerInstanceId,
            providerRegistry,
            eventStoreOverride ?? RoomEvents,
            roomEventSink);
}
