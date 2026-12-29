using Microsoft.AspNetCore.SignalR;
using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Hubs;
using Musically.API.Music;
using Musically.API.Persistence.Projectors;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.RoomState;
using Npgsql;

namespace Musically.Tests.Infrastructure;

internal sealed class StrictHotPathStoreSet
{
    private readonly HotPathCallGuard _guard = new();

    public StrictHotPathStoreSet(NpgsqlDataSource dataSource)
    {
        Bundle = new PostgresStoreBundle(dataSource);
        RoomCreation = Bundle.RoomCreation;
        RoomMembership = Bundle.RoomMembership;
        RoomRoster = Bundle.RoomRoster;
        RoundStore = new GuardedRoundStore(Bundle.RoundStore, _guard);
        RoomLifecycle = new GuardedRoomLifecycleStore(Bundle.RoomLifecycle, _guard);
        Moderation = new GuardedModerationStore(Bundle.Moderation, _guard);
        PlayerPresence = new GuardedPlayerPresenceStore(Bundle.PlayerPresence, _guard);
        RoomRecovery = new GuardedRecoveryStore(Bundle.RoomRecovery, _guard);
        RoomEvents = new GuardedRoomEventStore(Bundle.RoomEvents, _guard);
        RoomEventSink = new RoomEventPersistenceHostedService(Bundle.RoomEvents, Bundle.Projector);
    }

    public PostgresStoreBundle Bundle { get; }
    public IRoomCreationStore RoomCreation { get; }
    public IRoomMembershipStore RoomMembership { get; }
    public IRoomRosterReader RoomRoster { get; }
    public IRoundStore RoundStore { get; }
    public IRoomLifecycleStore RoomLifecycle { get; }
    public IModerationStore Moderation { get; }
    public IPlayerPresenceStore PlayerPresence { get; }
    public IRoomRecoveryStore RoomRecovery { get; }
    public IRoomEventStore RoomEvents { get; }
    public IRoomEventSink RoomEventSink { get; }

    public bool FailOnAnyCall
    {
        get => _guard.FailOnAnyCall;
        set => _guard.FailOnAnyCall = value;
    }

    public int CallCount => _guard.CallCount;

    public Task SeedTracksAsync(IEnumerable<SelectedTrack> tracks, CancellationToken cancellationToken = default) =>
        Bundle.SeedTracksAsync(tracks, cancellationToken);

    public EngineTestHarness CreateHarness(
        IHubContext<GameHub, IGameClient> hubContext,
        TimeProvider? timeProvider = null,
        string ownerInstanceId = "node-test-1",
        IMusicProviderRegistry? providerRegistry = null) =>
        EngineTestHarness.Create(
            RoomCreation,
            RoomMembership,
            RoomRoster,
            RoundStore,
            RoomLifecycle,
            Moderation,
            PlayerPresence,
            RoomRecovery,
            hubContext,
            timeProvider,
            ownerInstanceId,
            providerRegistry,
            RoomEvents,
            RoomEventSink);

    private sealed class GuardedRoundStore(IRoundStore inner, HotPathCallGuard guard) : IRoundStore
    {
        public Task<SelectedTrack> SelectNextTrackAsync(string roomCode, CancellationToken cancellationToken = default)
        {
            guard.Record(nameof(SelectNextTrackAsync));
            return inner.SelectNextTrackAsync(roomCode, cancellationToken);
        }

        public Task<SelectedTrack> SelectNextTrackAsync(
            string roomCode,
            string? providerType,
            IReadOnlyCollection<Guid>? allowedTrackIds,
            Guid? preferredTrackId,
            CancellationToken cancellationToken = default)
        {
            guard.Record(nameof(SelectNextTrackAsync));
            return inner.SelectNextTrackAsync(roomCode, providerType, allowedTrackIds, preferredTrackId, cancellationToken);
        }

        public Task<StartedRoundRecord> StartRoundAsync(
            string roomCode, Guid hostUserId, string hostToken, int roundNumber, int gameRoundNumber, int songNumber,
            string maskedInitial, string? providerType = null, IReadOnlyCollection<Guid>? allowedTrackIds = null,
            Guid? preferredTrackId = null, CancellationToken cancellationToken = default)
        {
            guard.Record(nameof(StartRoundAsync));
            return inner.StartRoundAsync(roomCode, hostUserId, hostToken, roundNumber, gameRoundNumber, songNumber, maskedInitial, providerType, allowedTrackIds, preferredTrackId, cancellationToken);
        }

        public Task<StartedRoundRecord> StartRoundForAutoAdvanceAsync(
            string roomCode, Guid hostUserId, int roundNumber, int gameRoundNumber, int songNumber,
            string maskedInitial, string? providerType = null, IReadOnlyCollection<Guid>? allowedTrackIds = null,
            Guid? preferredTrackId = null, CancellationToken cancellationToken = default)
        {
            guard.Record(nameof(StartRoundForAutoAdvanceAsync));
            return inner.StartRoundForAutoAdvanceAsync(roomCode, hostUserId, roundNumber, gameRoundNumber, songNumber, maskedInitial, providerType, allowedTrackIds, preferredTrackId, cancellationToken);
        }

        public Task UpdateRoundPlanConfigAsync(string roomCode, RoomRoundPlanSpec updatedPlan, CancellationToken cancellationToken = default)
        {
            guard.Record(nameof(UpdateRoundPlanConfigAsync));
            return inner.UpdateRoundPlanConfigAsync(roomCode, updatedPlan, cancellationToken);
        }

        public Task SyncRoundPlansAndTotalRoundsAsync(string roomCode, int totalRounds, IReadOnlyList<RoomRoundPlanSpec> plans, CancellationToken cancellationToken = default)
        {
            guard.Record(nameof(SyncRoundPlansAndTotalRoundsAsync));
            return inner.SyncRoundPlansAndTotalRoundsAsync(roomCode, totalRounds, plans, cancellationToken);
        }

        public Task<IReadOnlyList<SelectedTrack>> GetTracksByIdsAsync(IReadOnlyCollection<Guid> trackIds, CancellationToken cancellationToken = default)
        {
            guard.Record(nameof(GetTracksByIdsAsync));
            return inner.GetTracksByIdsAsync(trackIds, cancellationToken);
        }

        public Task CompleteRoundAsync(string roomCode, Guid roundId, DateTimeOffset endedAtUtc, CompleteRoundPersistenceOptions? options = null, CancellationToken cancellationToken = default)
        {
            guard.Record(nameof(CompleteRoundAsync));
            return inner.CompleteRoundAsync(roomCode, roundId, endedAtUtc, options, cancellationToken);
        }
    }

    private sealed class GuardedRoomLifecycleStore(IRoomLifecycleStore inner, HotPathCallGuard guard) : IRoomLifecycleStore
    {
        public Task<RoomStatus?> GetRoomStatusAsync(string roomCode, CancellationToken cancellationToken = default)
        {
            guard.Record(nameof(GetRoomStatusAsync));
            return inner.GetRoomStatusAsync(roomCode, cancellationToken);
        }

        public Task<IReadOnlyList<string>> GetOpenRoomCodesByHostAsync(Guid hostUserId, CancellationToken cancellationToken = default)
        {
            guard.Record(nameof(GetOpenRoomCodesByHostAsync));
            return inner.GetOpenRoomCodesByHostAsync(hostUserId, cancellationToken);
        }

        public Task FinishRoomAsync(string roomCode, CancellationToken cancellationToken = default)
        {
            guard.Record(nameof(FinishRoomAsync));
            return inner.FinishRoomAsync(roomCode, cancellationToken);
        }

        public Task UpdateHeartbeatAsync(string roomCode, string ownerInstanceId, CancellationToken cancellationToken = default)
        {
            guard.Record(nameof(UpdateHeartbeatAsync));
            return inner.UpdateHeartbeatAsync(roomCode, ownerInstanceId, cancellationToken);
        }

        public Task UpdateHeartbeatsAsync(IReadOnlyCollection<string> roomCodes, string ownerInstanceId, CancellationToken cancellationToken = default)
        {
            guard.Record(nameof(UpdateHeartbeatsAsync));
            return inner.UpdateHeartbeatsAsync(roomCodes, ownerInstanceId, cancellationToken);
        }

        public Task UpdateDisplayTokenHashAsync(string roomCode, string displayTokenHash, CancellationToken cancellationToken = default)
        {
            guard.Record(nameof(UpdateDisplayTokenHashAsync));
            return inner.UpdateDisplayTokenHashAsync(roomCode, displayTokenHash, cancellationToken);
        }

        public Task UpdateRoomOptionsAsync(RoomOptionsPersistenceRequest options, CancellationToken cancellationToken = default)
        {
            guard.Record(nameof(UpdateRoomOptionsAsync));
            return inner.UpdateRoomOptionsAsync(options, cancellationToken);
        }
    }

    private sealed class GuardedModerationStore(IModerationStore inner, HotPathCallGuard guard) : IModerationStore
    {
        public Task PersistScoreAdjustmentAsync(ScoreAdjustmentPersistenceRequest request, CancellationToken cancellationToken = default)
        {
            guard.Record(nameof(PersistScoreAdjustmentAsync));
            return inner.PersistScoreAdjustmentAsync(request, cancellationToken);
        }

        public Task PersistPlayerKickAsync(KickPlayerPersistenceRequest request, CancellationToken cancellationToken = default)
        {
            guard.Record(nameof(PersistPlayerKickAsync));
            return inner.PersistPlayerKickAsync(request, cancellationToken);
        }
    }

    private sealed class GuardedPlayerPresenceStore(IPlayerPresenceStore inner, HotPathCallGuard guard) : IPlayerPresenceStore
    {
        public Task UpdatePlayerConnectionAsync(string roomCode, string playerSessionId, bool isConnected, CancellationToken cancellationToken = default)
        {
            guard.Record(nameof(UpdatePlayerConnectionAsync));
            return inner.UpdatePlayerConnectionAsync(roomCode, playerSessionId, isConnected, cancellationToken);
        }
    }

    private sealed class GuardedRecoveryStore(IRoomRecoveryStore inner, HotPathCallGuard guard) : IRoomRecoveryStore
    {
        public Task<IReadOnlyList<string>> ClaimAbandonedActiveRoomsAsync(string ownerInstanceId, TimeSpan staleAfter, bool includeOwnedOnStartup = false, CancellationToken cancellationToken = default, TimeSpan? maxActiveAbandonment = null, TimeSpan? maxLobbyAbandonment = null)
        {
            guard.Record(nameof(ClaimAbandonedActiveRoomsAsync));
            return inner.ClaimAbandonedActiveRoomsAsync(ownerInstanceId, staleAfter, includeOwnedOnStartup, cancellationToken, maxActiveAbandonment, maxLobbyAbandonment);
        }
    }

    private sealed class GuardedRoomEventStore(IRoomEventStore inner, HotPathCallGuard guard) : IRoomEventStore
    {
        public Task AppendEventsAsync(IReadOnlyList<PersistedRoomEventRecord> events, CancellationToken cancellationToken = default)
        {
            guard.Record(nameof(AppendEventsAsync));
            return inner.AppendEventsAsync(events, cancellationToken);
        }

        public Task UpsertSnapshotAsync(PersistedRoomSnapshotRecord snapshot, CancellationToken cancellationToken = default)
        {
            guard.Record(nameof(UpsertSnapshotAsync));
            return inner.UpsertSnapshotAsync(snapshot, cancellationToken);
        }

        public Task<RoomEventTailResult> LoadSnapshotAndTailAsync(string roomCode, CancellationToken cancellationToken = default)
        {
            guard.Record(nameof(LoadSnapshotAndTailAsync));
            return inner.LoadSnapshotAndTailAsync(roomCode, cancellationToken);
        }

        public Task<IReadOnlyList<PersistedRoomEventRecord>> LoadAllEventsAsync(string roomCode, CancellationToken cancellationToken = default)
        {
            guard.Record(nameof(LoadAllEventsAsync));
            return inner.LoadAllEventsAsync(roomCode, cancellationToken);
        }
    }
}
