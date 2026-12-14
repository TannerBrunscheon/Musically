using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Events;
using Musically.API.Game.Lifecycle;
using Musically.API.Game.Recovery;
using Musically.API.Hubs;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.RoomState;
using Musically.API.Security;

namespace Musically.API.Game.Grains;

/// <summary>
/// [Layer 4] Grain-internal lifecycle, activation hydration, and membership turn handler for <see cref="RoomGrain"/>.
/// </summary>
[EngineLayer(EngineTier.Hosting, "Orleans RoomGrain lifecycle & hydration turn handler")]
internal sealed class RoomGrainLifecycleHandler(
    RoomRegistry registry,
    ConnectionBindingRegistry connectionBindings,
    RoomBroadcaster broadcaster,
    IRoomLifecycleStore roomLifecycle,
    IPlayerPresenceStore playerPresence,
    TimeProvider timeProvider,
    IRoomEventStore? roomEventStore = null)
{
    public async Task<RoomRuntimeState?> TryHydrateRecoveredAsync(string roomCode, CancellationToken cancellationToken)
    {
        if (roomEventStore is null)
        {
            return null;
        }

        RoomEventTailResult? tail = await roomEventStore.LoadSnapshotAndTailAsync(roomCode, cancellationToken);
        if (tail.Snapshot is null && tail.TailEvents.Count == 0)
        {
            return null;
        }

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
        return restored;
    }

    public RoomRuntimeState InitializeCreatedRoom(InitializeCreatedRoomRequest request)
    {
        RoomRuntimeState state = RoomCreationPlanner.CreateRuntimeState(request, registry.EventSink);
        state.RecordAndApplyEvent(new HostJoinedEvent(state.HostUserId, state.HostTokenHash), request.CreatedAtUtc);
        state.HostConnectionIds.Add(request.HostConnectionId);
        connectionBindings.Set(
            request.HostConnectionId,
            new ConnectionBinding(state.RoomCode, ConnectionRole.Host, PlayerSessionId: null));
        return state;
    }

    public RoomRuntimeState EnsureStateFromSnapshot(
        RoomRuntimeState? existing,
        RoomSyncSnapshotDto snapshot,
        Guid hostUserId,
        string hostTokenHash,
        RoomMusicSourceMetadata? musicSource) =>
        existing ?? registry.GetOrCreateRoomFromSnapshot(snapshot, hostUserId, hostTokenHash, musicSource);

    public RoomRuntimeState EnsureStartedState(
        RoomRuntimeState? existing,
        string roomCode,
        Guid hostUserId,
        string? hostToken,
        int totalRounds)
    {
        if (existing is not null)
        {
            return existing;
        }

        return registry.Rooms.GetOrAdd(
            roomCode,
            code =>
            {
                RoomRuntimeState created = new(
                    code,
                    hostUserId,
                    "Host",
                    string.IsNullOrWhiteSpace(hostToken) ? string.Empty : SecurityGuards.HashHostToken(hostToken),
                    totalRounds);
                created.AttachEventSink(registry.EventSink);
                return created;
            });
    }

    public RoomSyncSnapshotDto BindJoinedHost(
        RoomRuntimeState state,
        RoomSyncSnapshotDto dbSnapshot,
        Guid callerUserId,
        string hostTokenHash,
        string connectionId,
        RoomMusicSourceMetadata musicSource,
        bool isRecovery)
    {
        RoomRegistry.ApplyMusicSourceIfMissingUnderLock(state, musicSource);

        return registry.BindJoinedHostUnderLock(
            state,
            callerUserId,
            hostTokenHash,
            connectionId,
            timeProvider.GetUtcNow(),
            dbSnapshot.TopPlayers,
            isRecovery);
    }

    public PlayerJoinResult BindJoinedPlayer(
        RoomRuntimeState state,
        PlayerJoinResult directoryResult,
        string normalizedPlayerSessionId,
        Guid? userId,
        string sanitizedName,
        string connectionId)
    {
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
        return new PlayerJoinResult(
            liveSnapshot,
            activeCount,
            liveSnapshot.TopPlayers,
            player.PublicPlayerId);
    }

    public static RoomPlayersPageDto? GetRoomPlayersPage(
        RoomRuntimeState? state,
        Guid callerUserId,
        int page,
        int pageSize)
    {
        if (state is null || state.HostUserId == Guid.Empty)
        {
            return null;
        }

        if (state.HostUserId != callerUserId)
        {
            throw new InvalidOperationException("Room not found or caller is not the room host.");
        }

        return state.BuildConnectedPlayersPage(page, pageSize);
    }

    public async Task LinkClaimedPlayerSessionAsync(
        RoomRuntimeState? state,
        string normalizedPlayerSessionId,
        Guid userId)
    {
        if (state is null)
        {
            return;
        }

        LinkClaimedPlayerOutcome outcome = LifecycleDecisions.DecideLinkClaimedPlayer(
            state,
            normalizedPlayerSessionId,
            userId,
            timeProvider.GetUtcNow());

        if (outcome is ClaimedPlayerUpdated updated)
        {
            await broadcaster.HostAndDisplay(updated.RoomCode)
                .RoomRosterUpdated(updated.ActivePlayerCount, updated.TopPlayers);
        }
    }

    public async Task FinishGameAsync(
        RoomRuntimeState state,
        Guid hostUserId,
        string? hostToken,
        bool allowAutoAdvance)
    {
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
    }

    public async Task HandleDisconnectAsync(
        RoomRuntimeState? state,
        ConnectionBinding binding,
        string connectionId)
    {
        if (state is null)
        {
            return;
        }

        DisconnectOutcome outcome = LifecycleDecisions.DecideDisconnect(
            state,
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
}
