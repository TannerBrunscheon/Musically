using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Moderation;
using Musically.API.Game.Options;
using Musically.API.Game.Queue;
using Musically.API.Game.Stage;
using Musically.API.Hubs;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.RoomState;
using Musically.API.Security;

namespace Musically.API.Game.Grains;

/// <summary>
/// [Layer 4] Grain-internal handler for Stage display, room options, moderation, and round queue turns on <see cref="RoomGrain"/>.
/// </summary>
[EngineLayer(EngineTier.Hosting, "Orleans RoomGrain Stage/Options/Moderation/Queue turn handler")]
internal sealed class RoomGrainEdgeHandler(
    ConnectionBindingRegistry connectionBindings,
    RoomBroadcaster broadcaster,
    IRoomLifecycleStore roomLifecycle,
    IModerationStore moderation,
    IRoundStore roundStore,
    GameTimeProvider timeProvider)
{
    public async Task<DisplayTokenResultDto> GetOrRotateDisplayTokenAsync(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        bool forceRotate)
    {
        DisplayTokenOutcome outcome = StageDisplayDecisions.DecideGetOrRotateDisplayToken(
            state,
            hostUserId,
            hostToken,
            forceRotate,
            connectionBindings.Connections,
            timeProvider.GetUtcNow());

        switch (outcome)
        {
            case ExistingDisplayTokenValid existing:
                return existing.Result;

            case RotatedDisplayToken rotated:
                await roomLifecycle.UpdateDisplayTokenHashAsync(rotated.RoomCode, rotated.NewHashToPersist, CancellationToken.None);

                if (rotated.RevokedConnectionIds.Length > 0)
                {
                    string displayGroup = GameGroupNames.DisplayGroup(rotated.RoomCode);
                    foreach (string revokedId in rotated.RevokedConnectionIds)
                    {
                        await broadcaster.Client(revokedId).DisplayTokenRevoked(rotated.RoomCode);
                        await broadcaster.RemoveFromGroupAsync(revokedId, displayGroup, CancellationToken.None);
                    }
                }

                return rotated.Result;

            default:
                throw new InvalidOperationException($"Unexpected display token outcome: {outcome.GetType().Name}.");
        }
    }

    public static DisplayJoinCheckOutcome CheckDisplayJoin(RoomRuntimeState? state, string displayToken)
    {
        if (state is null || string.IsNullOrWhiteSpace(state.DisplayTokenHash))
        {
            return new DisplayJoinCheckOutcome(RequiresDbLoad: true);
        }

        if (!SecurityGuards.VerifyHostToken(displayToken, state.DisplayTokenHash))
        {
            throw new InvalidOperationException("Invalid or revoked stage display link.");
        }

        return new DisplayJoinCheckOutcome(RequiresDbLoad: false);
    }

    public RoomSyncSnapshotDto JoinRoomAsDisplay(
        RoomRuntimeState state,
        string displayToken,
        string connectionId,
        RoomSyncSnapshotDto? dbSnapshot,
        RoomMusicSourceMetadata? musicSource)
    {
        if (musicSource is not null)
        {
            RoomStateHydration.ApplyMusicSourceIfMissing(state, musicSource);
        }

        return StageDisplayDecisions.DecideJoinDisplay(
            state,
            displayToken,
            connectionId,
            timeProvider.GetUtcNow(),
            dbSnapshot?.TopPlayers,
            connectionBindings.Connections);
    }

    public static DisplayPlayersPageOutcome TryGetDisplayPlayersPage(
        RoomRuntimeState? state,
        string displayToken,
        int page,
        int pageSize)
    {
        if (state is null || string.IsNullOrWhiteSpace(state.DisplayTokenHash))
        {
            return new DisplayPlayersPageOutcome(ServedFromGrain: false);
        }

        if (!SecurityGuards.VerifyHostToken(displayToken, state.DisplayTokenHash))
        {
            throw new InvalidOperationException("Invalid or revoked stage display link.");
        }

        return new DisplayPlayersPageOutcome(
            ServedFromGrain: true,
            Page: state.BuildConnectedPlayersPage(page, pageSize));
    }

    public async Task<RoomOptionsDto> UpdateRoomOptionsAsync(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        UpdateRoomOptionsInputDto options,
        Action syncTickTimer)
    {
        ArgumentNullException.ThrowIfNull(options);
        int? validatedRevealMs = options.ScoreboardRevealIntervalMs.HasValue
            ? ScoreCalculator.ValidateRevealStepIntervalMs(options.ScoreboardRevealIntervalMs.Value)
            : null;

        UpdatedRoomOptionsDispatch dispatch = RoomOptionsDecisions.DecideUpdateRoomOptions(
            state,
            hostUserId,
            hostToken,
            options,
            validatedRevealMs,
            timeProvider.GetUtcNow());

        syncTickTimer();

        await roomLifecycle.UpdateRoomOptionsAsync(dispatch.PersistenceRequest, CancellationToken.None);
        await broadcaster.Room(dispatch.RoomCode).RoomOptionsUpdated(dispatch.UpdatedOptions);
        return dispatch.UpdatedOptions;
    }

    public static ModerationRosterPageDto GetModerationRoster(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        string? search,
        int page,
        int pageSize) =>
        ModerationDecisions.BuildRosterPage(state, hostUserId, hostToken, search, page, pageSize);

    public async Task<ModerationPlayerDto> AdjustPlayerScoreAsync(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        Guid playerId,
        int gameRoundNumber,
        int deltaPoints,
        string? reason)
    {
        string? normalizedReason = ModerationDecisions.NormalizeReason(reason);
        AdjustScoreDispatch dispatch = ModerationDecisions.DecideAdjustScore(
            state,
            hostUserId,
            hostToken,
            playerId,
            gameRoundNumber,
            deltaPoints,
            normalizedReason,
            timeProvider.GetUtcNow());

        await moderation.PersistScoreAdjustmentAsync(dispatch.PersistenceRequest, CancellationToken.None);
        await broadcaster.HostAndDisplay(dispatch.RoomCode)
            .RoomRosterUpdated(dispatch.ActivePlayerCount, dispatch.TopPlayers);
        await broadcaster.Room(dispatch.RoomCode)
            .StandingsUpdated(dispatch.UpdatedSummary, dispatch.TopPlayers);

        return dispatch.UpdatedPlayer;
    }

    public async Task KickPlayerAsync(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        Guid playerId,
        string? reason)
    {
        string? normalizedReason = ModerationDecisions.NormalizeReason(reason);
        KickPlayerDispatch dispatch = ModerationDecisions.DecideKickPlayer(
            state,
            hostUserId,
            hostToken,
            playerId,
            normalizedReason,
            connectionBindings.Connections,
            timeProvider.GetUtcNow());

        await moderation.PersistPlayerKickAsync(dispatch.PersistenceRequest, CancellationToken.None);

        string playersGroup = GameGroupNames.PlayersGroup(dispatch.RoomCode);
        foreach (string connId in dispatch.EvictedConnectionIds)
        {
            await broadcaster.Client(connId).KickedFromRoom(dispatch.RoomCode, "Removed from room");
            await broadcaster.RemoveFromGroupAsync(connId, playersGroup, CancellationToken.None);
        }

        await broadcaster.HostAndDisplay(dispatch.RoomCode)
            .RoomRosterUpdated(dispatch.ActivePlayerCount, dispatch.TopPlayers);
        await broadcaster.Room(dispatch.RoomCode)
            .StandingsUpdated(dispatch.UpdatedSummary, dispatch.TopPlayers);
    }

    public static Guid[] GetMissingQueueTrackIds(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        int? gameRoundNumber,
        bool includePool,
        Guid? validatePoolTrackId)
    {
        HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);
        if (validatePoolTrackId.HasValue)
        {
            if (!gameRoundNumber.HasValue)
            {
                throw new ArgumentException("Game round number is required when validating a pool track.", nameof(gameRoundNumber));
            }

            RoomRoundPlanState singlePlan = QueueValidationHelpers.RequireRoundPlanUnderLock(state, gameRoundNumber.Value);
            QueueValidationHelpers.ValidateTrackInRoundPool(singlePlan, validatePoolTrackId.Value);
            return state.TrackMetadataById.ContainsKey(validatePoolTrackId.Value) ? [] : [validatePoolTrackId.Value];
        }

        List<Guid> missingIds = [];
        if (!gameRoundNumber.HasValue)
        {
            QueueValidationHelpers.CollectMissingTrackIdsUnderLock(state, missingIds, includePools: includePool);
        }
        else if (includePool)
        {
            RoomRoundPlanState plan = QueueValidationHelpers.RequireRoundPlanUnderLock(state, gameRoundNumber.Value);
            if (plan.PlaylistTrackIds is { Count: > 0 })
            {
                foreach (Guid id in plan.PlaylistTrackIds)
                {
                    if (!state.TrackMetadataById.ContainsKey(id))
                    {
                        missingIds.Add(id);
                    }
                }
            }
        }

        return missingIds.Count == 0 ? [] : [.. missingIds.Distinct()];
    }

    public static RoomQueueDto GetUpcomingQueue(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        IReadOnlyList<SelectedTrack>? prefetchedTracks)
    {
        HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);
        CachePrefetchedTracks(state, prefetchedTracks);
        return state.BuildRoomQueue();
    }

    public static IReadOnlyList<PlaylistTrackOptionDto> SearchRoundPlaylistTracks(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        string? query,
        int limit,
        IReadOnlyList<SelectedTrack>? prefetchedTracks)
    {
        HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);
        CachePrefetchedTracks(state, prefetchedTracks);
        RoomRoundPlanState plan = QueueValidationHelpers.RequireRoundPlanUnderLock(state, gameRoundNumber);
        List<Guid> poolIds = plan.PlaylistTrackIds is { Count: > 0 } ? [.. plan.PlaylistTrackIds] : [];
        int clampedLimit = Math.Clamp(limit, 1, 50);
        string trimmedQuery = query?.Trim() ?? string.Empty;
        return QueueTrackResolver.SearchPoolMatches(state, plan, poolIds, trimmedQuery, clampedLimit);
    }

    public Task<RoomQueueDto> ExecuteQueueMutationAsync(
        RoomRuntimeState state,
        IReadOnlyList<SelectedTrack>? prefetchedTracks,
        Func<DateTimeOffset, QueueMutationDispatch> decide,
        Action syncTickTimer)
    {
        CachePrefetchedTracks(state, prefetchedTracks);
        QueueMutationDispatch dispatch = decide(timeProvider.GetUtcNow());
        syncTickTimer();
        return DispatchQueueMutationAsync(dispatch);
    }

    public static void EnsureHostAndUnstartedRound(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber)
    {
        HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);
        QueueValidationHelpers.EnsureRoundUnstartedUnderLock(state, gameRoundNumber);
    }

    public Task<RoomQueueDto> CommitUpdatedRoundPlaylistAsync(
        RoomRuntimeState state,
        CommitUpdatedPlaylistRequest request,
        Action syncTickTimer)
    {
        QueueMutationDispatch dispatch = QueuePlanMutationHelper.DecideUpdatePlaylist(
            state,
            request.HostUserId,
            request.HostToken,
            request.GameRoundNumber,
            request.ProviderType,
            request.ExternalPlaylistId,
            request.PlaylistName,
            request.ResolvedTracks,
            request.DistinctIds,
            timeProvider.GetUtcNow());

        syncTickTimer();
        return DispatchQueueMutationAsync(dispatch);
    }

    private static void CachePrefetchedTracks(RoomRuntimeState state, IReadOnlyList<SelectedTrack>? prefetchedTracks)
    {
        if (prefetchedTracks is not { Count: > 0 })
        {
            return;
        }

        foreach (SelectedTrack track in prefetchedTracks)
        {
            state.TrackMetadataById[track.TrackId] = track;
        }
    }

    private async Task<RoomQueueDto> DispatchQueueMutationAsync(QueueMutationDispatch dispatch)
    {
        await roundStore.UpdateRoundPlanConfigAsync(dispatch.RoomCode, dispatch.UpdatedSpec, CancellationToken.None);

        if (dispatch.ShrinkFinalizedRound is { } finalized && finalized.RoundId != Guid.Empty)
        {
            await roundStore.CompleteRoundAsync(
                dispatch.RoomCode,
                finalized.RoundId,
                finalized.CompletedAtUtc,
                finalized.PersistenceOptions,
                CancellationToken.None);
        }

        await broadcaster.Host(dispatch.RoomCode).RoomQueueUpdated(dispatch.UpdatedQueue);

        IGameClient clients = broadcaster.Room(dispatch.RoomCode);
        if (dispatch.UpdatedSongContext is not null)
        {
            await clients.SongContextUpdated(dispatch.UpdatedSongContext);
        }

        if (dispatch.ShrinkFinalizedRound is { } summaryDispatch)
        {
            await clients.StageSummaryUpdated(summaryDispatch.Summary);
            if (summaryDispatch.GameEnded)
            {
                await clients.GameEnded(summaryDispatch.TotalRounds, summaryDispatch.Top15);
            }
        }

        return dispatch.UpdatedQueue;
    }
}
