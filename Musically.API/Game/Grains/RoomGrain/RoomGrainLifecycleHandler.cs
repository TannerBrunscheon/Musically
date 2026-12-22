using Microsoft.Extensions.Logging.Abstractions;
using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Events;
using Musically.API.Game.Shared;
using Musically.API.Game.Teams;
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

    public void LogWakeRecoveryOutcome(string roomCode, bool hydrated)
    {
        if (hydrated)
        {
            _logger.LogInformation(
                "Recovered room grain {RoomCode} hydrated event-backed state on wake.",
                roomCode);
        }
        else
        {
            _logger.LogWarning(
                "Recovered room grain {RoomCode} has no event-backed state to hydrate on wake.",
                roomCode);
        }
    }

    internal ConnectionBindingRegistry ConnectionBindings => connectionBindings;

    public async Task<RoomRuntimeState?> TryHydrateRecoveredAsync(string roomCode, CancellationToken cancellationToken)
    {
        if (eventReaderGateway is null)
        {
            return null;
        }

        (string? snapshotJson, long snapshotSeq, int snapshotSchemaVersion, IReadOnlyList<(long Seq, string RoomCode, DateTimeOffset OccurredAtUtc, int SchemaVersion, string EventType, string PayloadJson)> tailEvents) =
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
                RoomEventSerializer.DeserializePayload(e.EventType, e.PayloadJson, e.SchemaVersion)))
            .ToArray();

        RoomRuntimeState restored = snapshotJson is not null
            ? RoomSnapshotMapper.Restore(
                RoomSnapshotMapper.Deserialize(snapshotJson, snapshotSchemaVersion),
                snapshotSeq,
                tailEnvelopes)
            : RoomEventStream.Replay(tailEnvelopes);

        restored.AttachEventSink(activeRooms.EventSink);

        DateTimeOffset now = timeProvider.GetUtcNow();
        if (restored.IsPlaying)
        {
            restored.LastHostHeartbeatUtc = now;
            if (restored.HostConnectionIds.Count == 0)
            {
                restored.HostDisconnectedAtUtc ??= now;
            }
        }

        await BroadcastCatchUpRevealsAsync(restored, now);
        return restored;
    }

    private async Task BroadcastCatchUpRevealsAsync(RoomRuntimeState state, DateTimeOffset now)
    {
        if (state.CurrentRound is not { } round || state.Status is not (RoomStatus.Playing or RoomStatus.Paused))
        {
            return;
        }

        IReadOnlyList<RevealStep> dueSteps = round.Schedule.GetRevealedAtOrBefore(state.ComputeEffectiveElapsedMs(now));
        List<CharRevealDto>? catchUpReveals = null;
        foreach (RevealStep step in dueSteps)
        {
            if (state.TryApplyReveal(step.Target, step.Index, step.Char))
            {
                catchUpReveals ??= [];
                catchUpReveals.Add(new CharRevealDto(step.Index, step.Char, step.Target));
            }
        }

        if (catchUpReveals is { Count: > 0 })
        {
            await broadcaster.BroadcastRevealChunksAsync(state.RoomCode, round.RoundId, catchUpReveals);
        }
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
            request.Options,
            request.DisplayToken,
            request.DisplayTokenHash,
            request.NormalizedDefaultProvider,
            request.NormalizedDefaultPlaylistId,
            request.PrimaryPlaylistTrackIds,
            request.RoundPlans,
            request.AllResolvedSelectedTracks,
            request.CreatedAtUtc,
            activeRooms.EventSink);
        state.HostConnectionIds.Add(request.HostConnectionId);
        state.LeagueId = request.LeagueId;
        state.LeagueName = request.LeagueName;
        state.CountsTowardStandings = request.CountsTowardStandings;
        if (request.MatchSettings is not null)
        {
            TeamDecisions.ApplyInitialMatchSettings(state, request.MatchSettings, request.CreatedAtUtc);
        }
        connectionBindings.Set(
            request.HostConnectionId,
            new ConnectionBinding(state.RoomCode, ConnectionRole.Host, PlayerSessionId: null));
        return state;
    }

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
        Guid callerUserId,
        string hostTokenHash,
        string connectionId,
        bool isRecovery)
    {
        RoomSyncSnapshotDto snapshot = RoomStateHydration.BindJoinedHost(
            state,
            callerUserId,
            hostTokenHash,
            connectionId,
            timeProvider.GetUtcNow(),
            isRecovery);
        connectionBindings.Set(connectionId, new ConnectionBinding(state.RoomCode, ConnectionRole.Host, PlayerSessionId: null));
        return snapshot;
    }

    public PlayerJoinResult BindJoinedPlayer(
        RoomRuntimeState state,
        PlayerJoinDirectoryResult directoryResult,
        string normalizedPlayerSessionId,
        Guid? userId,
        string sanitizedName,
        string connectionId)
    {
        PlayerJoinResult result = LifecycleDecisions.DecideJoinPlayer(
            state,
            directoryResult,
            normalizedPlayerSessionId,
            userId,
            sanitizedName,
            connectionId,
            timeProvider.GetUtcNow());

        Guid? publicPlayerId = state.PlayersBySessionId.TryGetValue(normalizedPlayerSessionId, out RoomPlayerState? joined)
            ? joined.PublicPlayerId
            : null;
        connectionBindings.Set(
            connectionId,
            new ConnectionBinding(state.RoomCode, ConnectionRole.Player, normalizedPlayerSessionId, publicPlayerId));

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
        await broadcaster.Host(dispatch.RoomCode).HostUpNextUpdated(null);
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
        else if (role == ConnectionRole.Display)
        {
            await broadcaster.Host(state.RoomCode)
                .DisplayConnectionCountUpdated(state.DisplayConnectionIds.Count);
        }
    }
}
