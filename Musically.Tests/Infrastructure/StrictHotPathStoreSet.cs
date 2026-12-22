using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging.Abstractions;
using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Hubs;
using Musically.API.Music;
using Musically.API.Persistence.Projectors;
using Musically.API.Persistence.Projectors.InMemory;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.Rooms.InMemory;
using Musically.API.Persistence.RoomState;
using Musically.API.Persistence.RoomState.InMemory;
using Musically.API.Persistence.Shared;

namespace Musically.Tests.Infrastructure;

internal sealed class StrictHotPathStoreSet
{
    private readonly HotPathCallGuard _guard = new();

    public StrictHotPathStoreSet(IEnumerable<SelectedTrack>? seedTracks = null)
    {
        Database = new InMemoryRoomDatabase(seedTracks);
        RoomCreation = new InMemoryRoomCreationStore(Database);
        RoomMembership = new InMemoryRoomMembershipStore(Database);
        RoomRoster = new InMemoryRoomRosterReader(Database);
        InMemoryRoundStore rawRoundStore = new(Database);
        InMemoryPlaybackStateStore rawPlaybackState = new(Database);
        InMemoryRoomLifecycleStore rawRoomLifecycle = new(Database);
        InMemoryModerationStore rawModeration = new(Database);
        InMemoryPlayerPresenceStore rawPlayerPresence = new(Database);
        InMemoryRoomEventStore rawRoomEvents = new(Database);
        RoundStore = new GuardedRoundStore(rawRoundStore, _guard);
        PlaybackState = new GuardedPlaybackStateStore(rawPlaybackState, _guard);
        RoomLifecycle = new GuardedRoomLifecycleStore(rawRoomLifecycle, _guard);
        Moderation = new GuardedModerationStore(rawModeration, _guard);
        PlayerPresence = new GuardedPlayerPresenceStore(rawPlayerPresence, _guard);
        RoomRecovery = new GuardedRecoveryStore(new InMemoryRoomRecoveryStore(), _guard);
        RoomEvents = new GuardedRoomEventStore(rawRoomEvents, _guard);
        RoomEventRelationalProjector projector = new(
            new InMemoryRoomEventProjectorBackend(Database),
            rawRoundStore,
            rawPlaybackState,
            rawRoomLifecycle,
            rawModeration,
            rawPlayerPresence,
            NullLogger<RoomEventRelationalProjector>.Instance);
        RoomEventSink = new RoomEventPersistenceHostedService(rawRoomEvents, projector);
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
    public IRoomEventSink RoomEventSink { get; }

    public bool FailOnAnyCall
    {
        get => _guard.FailOnAnyCall;
        set => _guard.FailOnAnyCall = value;
    }

    public int CallCount => _guard.CallCount;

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
            PlaybackState,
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

    private sealed class GuardedPlaybackStateStore(IPlaybackStateStore inner, HotPathCallGuard guard) : IPlaybackStateStore
    {
        public Task MarkPlaybackStartedAsync(string roomCode, Guid roundId, DateTimeOffset startedAtUtc, CancellationToken cancellationToken = default)
        {
            guard.Record(nameof(MarkPlaybackStartedAsync));
            return inner.MarkPlaybackStartedAsync(roomCode, roundId, startedAtUtc, cancellationToken);
        }

        public Task MarkRoundPausedAsync(string roomCode, Guid roundId, DateTimeOffset pausedAtUtc, int lastKnownAudioOffsetMs = 0, CancellationToken cancellationToken = default)
        {
            guard.Record(nameof(MarkRoundPausedAsync));
            return inner.MarkRoundPausedAsync(roomCode, roundId, pausedAtUtc, lastKnownAudioOffsetMs, cancellationToken);
        }

        public Task MarkRoundResumedAsync(string roomCode, Guid roundId, int pausedDurationMs, int lastKnownAudioOffsetMs, CancellationToken cancellationToken = default)
        {
            guard.Record(nameof(MarkRoundResumedAsync));
            return inner.MarkRoundResumedAsync(roomCode, roundId, pausedDurationMs, lastKnownAudioOffsetMs, cancellationToken);
        }

        public Task UpdatePlaybackOffsetAsync(string roomCode, Guid roundId, int driftAdjustmentMs, int lastKnownAudioOffsetMs, CancellationToken cancellationToken = default)
        {
            guard.Record(nameof(UpdatePlaybackOffsetAsync));
            return inner.UpdatePlaybackOffsetAsync(roomCode, roundId, driftAdjustmentMs, lastKnownAudioOffsetMs, cancellationToken);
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
