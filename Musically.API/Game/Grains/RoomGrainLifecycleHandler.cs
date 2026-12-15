using Microsoft.Extensions.Logging.Abstractions;
using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Events;
using Musically.API.Game.Recovery;
using Musically.API.Game.Shared;
using Musically.API.Hubs;
using Musically.API.Security;

namespace Musically.API.Game.Grains;

/// <summary>
/// [Layer 3] Grain-internal lifecycle, activation hydration, abandoned-room recovery, heartbeat, and membership handler for <see cref="RoomGrain"/>.
/// </summary>
[EngineLayer(EngineTier.Host, "Orleans RoomGrain lifecycle, recovery & heartbeat turn handler")]
internal sealed class RoomGrainLifecycleHandler(
    ActiveRoomRegistry activeRooms,
    ConnectionBindingRegistry connectionBindings,
    RoomBroadcaster broadcaster,
    IRoomHeartbeatGateway heartbeatGateway,
    GameTimeProvider timeProvider,
    IRoomEventReaderGateway? eventReaderGateway = null,
    ILogger<RoomGrainLifecycleHandler>? logger = null,
    RoomLifecycleTimeoutOptions? timeoutOptions = null)
{
    private readonly ILogger<RoomGrainLifecycleHandler> _logger = logger ?? NullLogger<RoomGrainLifecycleHandler>.Instance;

    public RoomLifecycleTimeoutOptions TimeoutOptions { get; } = timeoutOptions ?? RoomLifecycleTimeoutOptions.Default;

    public async Task<RoomRuntimeState?> TryHydrateRecoveredAsync(string roomCode, CancellationToken cancellationToken)
    {
        if (eventReaderGateway is null)
        {
            return null;
        }

        (string? snapshotJson, long snapshotSeq, IReadOnlyList<(long Seq, string RoomCode, DateTimeOffset OccurredAtUtc, int SchemaVersion, string EventType, string PayloadJson)> tailEvents) =
            await eventReaderGateway.LoadSnapshotAndTailAsync(roomCode, cancellationToken);
        if (snapshotJson is null && tailEvents.Count == 0)
        {
            return null;
        }

        RoomEventEnvelope[] tailEnvelopes = tailEvents
            .Select(e => new RoomEventEnvelope(
                e.Seq,
                e.RoomCode,
                e.OccurredAtUtc,
                e.SchemaVersion,
                RoomEventSerializer.DeserializePayload(e.EventType, e.PayloadJson)))
            .ToArray();

        RoomRuntimeState restored = snapshotJson is not null
            ? RoomSnapshotMapper.Restore(
                RoomSnapshotMapper.Deserialize(snapshotJson),
                snapshotSeq,
                tailEnvelopes)
            : RoomEventStream.Replay(tailEnvelopes);

        restored.AttachEventSink(activeRooms.EventSink);
        return restored;
    }

    public async Task<RoomRuntimeState> RecoverAbandonedRoomAsync(
        RoomRuntimeState? existing,
        RecoveredRoomRecord recovered)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        RoomRuntimeState state;
        bool addedNew = false;
        List<CharRevealDto>? catchUpReveals = null;

        if (existing is not null)
        {
            state = existing;
            state.DisplayTokenHash ??= recovered.DisplayTokenHash;
            RoomRecoveryHydrationHelper.ReconcileRelationalSolvesAndPlayers(state, recovered);

            if (state.CurrentRound is null && recovered.CurrentRound is not null)
            {
                RoomRecoveryHydrationHelper.ApplyRoomMetadataUnderLock(state, recovered);
                RoomRecoveryHydrationHelper.RestorePlayersAndBlocklistUnderLock(state, recovered);
                catchUpReveals = RoomRecoveryHydrationHelper.RestoreCurrentRoundUnderLock(state, recovered, recovered.CurrentRound, now);
            }
            else if (state.CurrentRound is { } hydratedRound)
            {
                catchUpReveals = RoomRecoveryHydrationHelper.ApplyDueCatchUpReveals(state, hydratedRound.Schedule, now);
            }
        }
        else
        {
            addedNew = true;
            state = new RoomRuntimeState(
                recovered.RoomCode,
                recovered.HostUserId,
                recovered.HostName,
                recovered.HostTokenHash,
                recovered.TotalRounds,
                recovered.SongsPerRound,
                recovered.ScoringMode)
            {
                ProviderType = recovered.ProviderType,
                ExternalPlaylistId = recovered.ExternalPlaylistId,
                PlaylistTrackIds = recovered.PlaylistTrackIds,
                DisplayTokenHash = recovered.DisplayTokenHash,
                EndSongEarlyEnabled = recovered.EndSongEarlyEnabled,
                AutoAdvanceEnabled = recovered.AutoAdvanceEnabled,
                SummaryDurationMs = recovered.SummaryDurationMs,
                ScoreboardRevealIntervalMs = recovered.ScoreboardRevealIntervalMs,
                CurrentRoundNumber = recovered.CurrentRoundNumber,
                CurrentGameRoundNumber = recovered.CurrentGameRoundNumber,
                CurrentSongNumber = recovered.CurrentSongNumber
            };
            state.HydrateRecoveredStatus(recovered.Status);
            RoomStateHydration.HydrateRoundPlans(state, recovered.RoundPlans);
            state.AttachEventSink(activeRooms.EventSink);

            RoomRecoveryHydrationHelper.ApplyRoomMetadataUnderLock(state, recovered);
            RoomRecoveryHydrationHelper.RestorePlayersAndBlocklistUnderLock(state, recovered);

            if (recovered.CurrentRound is not null)
            {
                catchUpReveals = RoomRecoveryHydrationHelper.RestoreCurrentRoundUnderLock(state, recovered, recovered.CurrentRound, now);
            }
        }

        if (state.IsPlaying)
        {
            state.LastHostHeartbeatUtc = now;
            if (state.HostConnectionIds.Count == 0)
            {
                state.HostDisconnectedAtUtc ??= now;
            }
        }

        if (addedNew || state.CurrentRound is not null)
        {
            _logger.LogInformation(
                "Recovered abandoned room {RoomCode} (status={Status}, round={RoundNumber}, eventHydrated={EventHydrated}) onto instance {InstanceId}.",
                recovered.RoomCode,
                state.Status,
                state.CurrentRoundNumber,
                !addedNew,
                activeRooms.OwnerInstanceId);
        }

        if (catchUpReveals is { Count: > 0 } && state.CurrentRound is { } round)
        {
            await broadcaster.BroadcastRevealChunksAsync(recovered.RoomCode, round.RoundId, catchUpReveals);
        }

        return state;
    }

    public async Task PublishHeartbeatIfActiveAsync(RoomRuntimeState? state, string roomCode)
    {
        if (state is null || !state.RequiresHeartbeatPersistence)
        {
            return;
        }

        await heartbeatGateway.PublishHeartbeatAsync(roomCode, activeRooms.OwnerInstanceId, CancellationToken.None);
        state.LastHeartbeatPersistedUtc = timeProvider.GetUtcNow();
    }

    public static GrainLiveReplayOutcome BuildLiveReplaySnapshot(RoomRuntimeState? state)
    {
        if (state is null)
        {
            return new GrainLiveReplayOutcome(HasState: false, RoomStatus.Lobby, []);
        }

        if (state.Status != RoomStatus.Finished)
        {
            return new GrainLiveReplayOutcome(HasState: true, state.Status, []);
        }

        GrainReplayEnvelopeDto[] serialized = state.EventStream.Envelopes
            .Select(e =>
            {
                (string eventType, string payloadJson) = RoomEventSerializer.SerializePayload(e.Payload);
                return new GrainReplayEnvelopeDto(
                    e.Seq,
                    e.RoomCode,
                    e.OccurredAtUtc,
                    e.SchemaVersion,
                    eventType,
                    payloadJson);
            })
            .ToArray();

        return new GrainLiveReplayOutcome(HasState: true, RoomStatus.Finished, serialized);
    }

    public RoomRuntimeState InitializeCreatedRoom(InitializeCreatedRoomRequest request)
    {
        RoomRuntimeState state = RoomCreationRuntimePlanner.CreateRuntimeState(
            request.RoomCode,
            request.HostUserId,
            request.SanitizedHostName,
            request.HostTokenHash,
            request.ClampedRounds,
            request.ClampedSongsPerRound,
            request.ScoringMode,
            request.DisplayToken,
            request.DisplayTokenHash,
            request.AutoAdvance,
            request.ClampedSummaryDurationMs,
            request.EndSongEarlyEnabled,
            request.ValidatedRevealIntervalMs,
            request.NormalizedDefaultProvider,
            request.NormalizedDefaultPlaylistId,
            request.PrimaryPlaylistTrackIds,
            request.RoundPlans,
            request.AllResolvedSelectedTracks,
            request.CreatedAtUtc,
            activeRooms.EventSink);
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
        existing ?? RoomStateHydration.CreateFromSnapshot(snapshot, hostUserId, hostTokenHash, musicSource, activeRooms.EventSink);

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

        RoomRuntimeState created = new(
            roomCode,
            hostUserId,
            "Host",
            string.IsNullOrWhiteSpace(hostToken) ? string.Empty : SecurityGuards.HashHostToken(hostToken),
            totalRounds);
        created.AttachEventSink(activeRooms.EventSink);
        return created;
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
        RoomStateHydration.ApplyMusicSourceIfMissing(state, musicSource);

        RoomSyncSnapshotDto snapshot = RoomStateHydration.BindJoinedHost(
            state,
            callerUserId,
            hostTokenHash,
            connectionId,
            timeProvider.GetUtcNow(),
            dbSnapshot.TopPlayers,
            isRecovery);
        connectionBindings.Set(connectionId, new ConnectionBinding(state.RoomCode, ConnectionRole.Host, PlayerSessionId: null));
        return snapshot;
    }

    public PlayerJoinResult BindJoinedPlayer(
        RoomRuntimeState state,
        PlayerJoinResult directoryResult,
        string normalizedPlayerSessionId,
        Guid? userId,
        string sanitizedName,
        string connectionId)
    {
        RoomStateHydration.ApplyMusicSourceIfMissing(state, directoryResult.MusicSource);

        PlayerJoinResult result = LifecycleDecisions.DecideJoinPlayer(
            state,
            directoryResult,
            normalizedPlayerSessionId,
            userId,
            sanitizedName,
            connectionId,
            timeProvider.GetUtcNow());

        connectionBindings.Set(
            connectionId,
            new ConnectionBinding(state.RoomCode, ConnectionRole.Player, normalizedPlayerSessionId));

        return result;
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

        await BroadcastAndDrainFinishAsync(dispatch);
    }

    public HostRoomActivityOutcome? GetHostRoomActivity(RoomRuntimeState? state)
    {
        if (state is null)
        {
            return null;
        }

        bool recoverable = LifecycleDecisions.IsWithinHostProtectionWindow(
            state,
            timeProvider.GetUtcNow(),
            TimeoutOptions);

        return new HostRoomActivityOutcome(
            recoverable,
            state.Status,
            state.HostConnectionIds.Count > 0);
    }

    public async Task<bool> RunInactivityCheckAsync(
        RoomRuntimeState? state,
        Func<RoomRuntimeState, DateTimeOffset, EndRoundTickAction, Task> dispatchEndRoundAsync)
    {
        if (state is null)
        {
            return false;
        }

        DateTimeOffset nowUtc = timeProvider.GetUtcNow();
        InactivityTimeoutOutcome outcome = LifecycleDecisions.EvaluateInactivityTimeout(
            state,
            nowUtc,
            TimeoutOptions);

        switch (outcome.Value)
        {
            case InactivityFinishGame finish:
                await BroadcastAndDrainFinishAsync(finish.Dispatch);
                return true;

            case InactivitySkipBuffering skip:
                await dispatchEndRoundAsync(state, nowUtc, skip.SkipAction);
                return true;

            default:
                return false;
        }
    }

    private async Task BroadcastAndDrainFinishAsync(FinishGameDispatch dispatch)
    {
        IGameClient clients = broadcaster.Room(dispatch.RoomCode);
        await clients.StageSummaryUpdated(dispatch.SummaryDetails);
        await clients.GameEnded(dispatch.TotalRounds, dispatch.FinalLeaderboard);
        if (activeRooms.EventSink is not null)
        {
            await activeRooms.EventSink.DrainAsync(CancellationToken.None);
        }
    }

    public async Task HandleDisconnectAsync(
        RoomRuntimeState? state,
        ConnectionRole role,
        string? playerSessionId,
        string connectionId)
    {
        if (state is null)
        {
            return;
        }

        DisconnectOutcome outcome = LifecycleDecisions.DecideDisconnect(
            state,
            role,
            playerSessionId,
            connectionId,
            timeProvider.GetUtcNow());

        if (outcome is DisconnectedPlayerPresence player)
        {
            await broadcaster.HostAndDisplay(player.RoomCode)
                .RoomRosterUpdated(player.ActivePlayerCount, player.TopPlayers);
        }
    }
}
