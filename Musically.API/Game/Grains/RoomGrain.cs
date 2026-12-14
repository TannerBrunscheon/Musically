using Microsoft.Extensions.Logging.Abstractions;
using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Events;
using Musically.API.Game.Flow;
using Musically.API.Game.Guessing;
using Musically.API.Game.Hosting;
using Musically.API.Game.Lifecycle;
using Musically.API.Game.Playback;
using Musically.API.Hubs;
using Musically.API.Music;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.RoomState;

namespace Musically.API.Game.Grains;

/// <summary>
/// [Layer 4] Single-threaded Orleans room virtual actor keyed by uppercase <c>roomCode</c>.
/// Executes room state transitions in FIFO grain turns without manual per-room mutexes,
/// persisting causal events asynchronously through <see cref="IRoomEventSink"/>.
/// </summary>
[EngineLayer(EngineTier.Hosting)]
public sealed partial class RoomGrain(
    RoomRegistry registry,
    ActiveRoomRegistry activeRooms,
    ConnectionBindingRegistry connectionBindings,
    RoomBroadcaster broadcaster,
    IRoomLifecycleStore roomLifecycle,
    IPlayerPresenceStore playerPresence,
    IRoundStore roundStore,
    IPlaybackStateStore playbackState,
    ISolveEventSink solveEventSink,
    TimeProvider timeProvider,
    IMusicProviderRegistry? providerRegistry = null,
    IRoomEventStore? roomEventStore = null,
    ILogger<RoomGrain>? logger = null) : Grain, IRoomGrain
{
    private readonly ILogger<RoomGrain> _logger = logger ?? NullLogger<RoomGrain>.Instance;
    private RoomRuntimeState? _state;
    private IGrainTimer? _tickTimer;

    public override async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        string roomCode = this.GetPrimaryKeyString();
        activeRooms.RegisterActivated(roomCode);

        // Adopt state when an existing pre-Orleans bridge collaborator already hydrated this room.
        if (_state is null && registry.Rooms.TryGetValue(roomCode, out RoomRuntimeState? existing))
        {
            _state = existing;
            await base.OnActivateAsync(cancellationToken);
            return;
        }

        if (_state is null && roomEventStore is not null)
        {
            RoomEventTailResult? tail = await roomEventStore.LoadSnapshotAndTailAsync(roomCode, cancellationToken);
            if (tail is not null && (tail.Snapshot is not null || tail.TailEvents.Count > 0))
            {
                RoomEventEnvelope[] tailEnvelopes = tail.TailEvents
                    .Select(e => new RoomEventEnvelope(
                        e.Seq,
                        e.RoomCode,
                        e.OccurredAtUtc,
                        e.SchemaVersion,
                        RoomEventSerializer.DeserializePayload(e.EventType, e.PayloadJson)))
                    .ToArray();

                RoomRuntimeState restored = tail.Snapshot is not null
                    ? RoomSnapshotMapper.Restore(
                        RoomSnapshotMapper.Deserialize(tail.Snapshot.SnapshotJson),
                        tail.Snapshot.Seq,
                        tailEnvelopes)
                    : RoomEventStream.Replay(tailEnvelopes);

                restored.AttachEventSink(registry.EventSink);
                AttachRuntimeState(restored);
            }
        }

        await base.OnActivateAsync(cancellationToken);
        SyncTickTimer();
    }

    public override Task OnDeactivateAsync(DeactivationReason reason, CancellationToken cancellationToken)
    {
        DisposeTickTimer();
        activeRooms.UnregisterDeactivated(this.GetPrimaryKeyString());
        return base.OnDeactivateAsync(reason, cancellationToken);
    }

    public Task InitializeCreatedRoomAsync(InitializeCreatedRoomRequest request)
    {
        RoomRuntimeState state = RoomCreationPlanner.CreateRuntimeState(request, registry.EventSink);
        state.RecordAndApplyEvent(new HostJoinedEvent(state.HostUserId, state.HostTokenHash), request.CreatedAtUtc);
        state.HostConnectionIds.Add(request.HostConnectionId);
        connectionBindings.Set(
            request.HostConnectionId,
            new ConnectionBinding(state.RoomCode, ConnectionRole.Host, PlayerSessionId: null));

        AttachRuntimeState(state);
        return Task.CompletedTask;
    }

    public Task<RoomSyncSnapshotDto> BindJoinedHostAsync(
        RoomSyncSnapshotDto dbSnapshot,
        Guid callerUserId,
        string hostTokenHash,
        string connectionId,
        RoomMusicSourceMetadata musicSource,
        bool isRecovery)
    {
        RoomRuntimeState state = EnsureStateFromSnapshot(dbSnapshot, callerUserId, hostTokenHash, musicSource);
        RoomRegistry.ApplyMusicSourceIfMissingUnderLock(state, musicSource);

        return Task.FromResult(registry.BindJoinedHostUnderLock(
            state,
            callerUserId,
            hostTokenHash,
            connectionId,
            timeProvider.GetUtcNow(),
            dbSnapshot.TopPlayers,
            isRecovery));
    }

    public Task<bool> IsPlayerKickedAsync(string normalizedPlayerSessionId, Guid? userId) =>
        Task.FromResult(_state?.IsPlayerKicked(normalizedPlayerSessionId, userId) ?? false);

    public Task<PlayerJoinResult> BindJoinedPlayerAsync(
        PlayerJoinResult directoryResult,
        string normalizedPlayerSessionId,
        Guid? userId,
        string sanitizedName,
        string connectionId)
    {
        RoomRuntimeState state = EnsureStateFromSnapshot(
            directoryResult.Snapshot,
            hostUserId: Guid.Empty,
            hostTokenHash: string.Empty,
            directoryResult.MusicSource);

        RoomRegistry.ApplyMusicSourceIfMissingUnderLock(state, directoryResult.MusicSource);

        bool duplicateInMemory = state.PlayersBySessionId.Values.Any(p =>
            !string.Equals(p.PlayerSessionId, normalizedPlayerSessionId, StringComparison.Ordinal) &&
            string.Equals(p.DisplayName, sanitizedName, StringComparison.OrdinalIgnoreCase));
        if (duplicateInMemory)
        {
            throw new InvalidOperationException($"Username '{sanitizedName}' is already taken in this room.");
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        state.RecordAndApplyEvent(
            new PlayerJoinedEvent(
                normalizedPlayerSessionId,
                directoryResult.CallerPublicPlayerId,
                userId,
                sanitizedName,
                directoryResult.Snapshot.CallerTotalScore),
            now);

        RoomPlayerState player = state.PlayersBySessionId[normalizedPlayerSessionId];
        player.ConnectionIds.Add(connectionId);
        connectionBindings.Set(
            connectionId,
            new ConnectionBinding(state.RoomCode, ConnectionRole.Player, normalizedPlayerSessionId));

        RoomSyncSnapshotDto liveSnapshot = state.BuildSyncSnapshot(
            callerPlayerSessionId: normalizedPlayerSessionId,
            includeHostPlayback: false,
            nowUtc: now);

        int activeCount = Math.Max(state.ActiveConnectedPlayerCount, directoryResult.ActivePlayerCount);
        return Task.FromResult(new PlayerJoinResult(
            liveSnapshot,
            activeCount,
            liveSnapshot.TopPlayers,
            player.PublicPlayerId));
    }

    public Task<RoomPlayersPageDto?> GetRoomPlayersPageAsync(Guid callerUserId, int page, int pageSize)
    {
        if (_state is null || _state.HostUserId == Guid.Empty)
        {
            return Task.FromResult<RoomPlayersPageDto?>(null);
        }

        if (_state.HostUserId != callerUserId)
        {
            throw new InvalidOperationException("Room not found or caller is not the room host.");
        }

        return Task.FromResult<RoomPlayersPageDto?>(_state.BuildConnectedPlayersPage(page, pageSize));
    }

    public async Task LinkClaimedPlayerSessionAsync(string normalizedPlayerSessionId, Guid userId)
    {
        if (_state is null)
        {
            return;
        }

        LinkClaimedPlayerOutcome outcome = LifecycleDecisions.DecideLinkClaimedPlayer(
            _state,
            normalizedPlayerSessionId,
            userId,
            timeProvider.GetUtcNow());

        if (outcome is ClaimedPlayerUpdated updated)
        {
            await broadcaster.HostAndDisplay(updated.RoomCode)
                .RoomRosterUpdated(updated.ActivePlayerCount, updated.TopPlayers);
        }
    }

    public async Task FinishGameAsync(Guid hostUserId, string? hostToken, bool allowAutoAdvance)
    {
        RoomRuntimeState state = _state
            ?? throw new InvalidOperationException($"Room '{this.GetPrimaryKeyString()}' was not found.");

        FinishGameDispatch dispatch = LifecycleDecisions.DecideFinishGame(
            state,
            hostUserId,
            hostToken,
            allowAutoAdvance,
            timeProvider.GetUtcNow());

        await roomLifecycle.FinishRoomAsync(dispatch.RoomCode, CancellationToken.None);

        IGameClient clients = broadcaster.Room(dispatch.RoomCode);
        await clients.StageSummaryUpdated(dispatch.SummaryDetails);
        await clients.GameEnded(dispatch.TotalRounds, dispatch.FinalLeaderboard);
        SyncTickTimer();
    }

    public async Task HandleDisconnectAsync(ConnectionBinding binding, string connectionId)
    {
        if (_state is null)
        {
            return;
        }

        DisconnectOutcome outcome = LifecycleDecisions.DecideDisconnect(
            _state,
            binding,
            connectionId,
            timeProvider.GetUtcNow());

        if (outcome is DisconnectedPlayerPresence player)
        {
            await playerPresence.UpdatePlayerConnectionAsync(
                player.RoomCode,
                player.PlayerSessionId,
                isConnected: false,
                CancellationToken.None);

            await broadcaster.HostAndDisplay(player.RoomCode)
                .RoomRosterUpdated(player.ActivePlayerCount, player.TopPlayers);
        }
    }

    private RoomRuntimeState EnsureStateFromSnapshot(
        RoomSyncSnapshotDto snapshot,
        Guid hostUserId,
        string hostTokenHash,
        RoomMusicSourceMetadata? musicSource)
    {
        if (_state is not null)
        {
            return _state;
        }

        RoomRuntimeState state = registry.GetOrCreateRoomFromSnapshot(snapshot, hostUserId, hostTokenHash, musicSource);
        AttachRuntimeState(state);
        return state;
    }

    private void AttachRuntimeState(RoomRuntimeState state)
    {
        _state = state;
        registry.Rooms[state.RoomCode] = state;
        SyncTickTimer();
    }

    private void SyncTickTimer()
    {
        bool shouldTick = _state is not null &&
                          (_state.IsPlaying || (_state.IsSummaryPhase && _state.AutoAdvanceEnabled));
        if (shouldTick && _tickTimer is null)
        {
            _tickTimer = this.RegisterGrainTimer(
                OnGrainTickTimerAsync,
                new GrainTimerCreationOptions
                {
                    DueTime = TimeSpan.FromMilliseconds(250),
                    Period = TimeSpan.FromMilliseconds(250),
                    KeepAlive = true
                });
        }
        else if (!shouldTick && _tickTimer is not null)
        {
            DisposeTickTimer();
        }
    }

    private void DisposeTickTimer()
    {
        _tickTimer?.Dispose();
        _tickTimer = null;
    }

    private async Task OnGrainTickTimerAsync(CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        GrainTickStepResult step = await RunTickStepAsync();
        if (step is { RequiresAutoAdvanceStart: true, AutoAdvancePrep: { } prep })
        {
            string roomCode = this.GetPrimaryKeyString();
            Guid hostUserId = step.AutoAdvanceHostUserId;
            IRoomGrain grainRef = GrainFactory.GetGrain<IRoomGrain>(roomCode);
            // Yield outside the grain turn so round DB start and external provider resolution never re-enter or stall this turn.
            _ = Task.Run(() => ExecuteExternalAutoAdvanceAsync(
                grainRef,
                roundStore,
                providerRegistry,
                roomCode,
                hostUserId,
                prep,
                _logger));
        }
    }
}
