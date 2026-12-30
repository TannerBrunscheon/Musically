using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Game.Engine;
using Musically.API.Game.Moderation;
using Musically.API.Game.Options;
using Musically.API.Game.Queue;
using Musically.API.Game.Shared;
using Musically.API.Game.Stage;
using Musically.API.Hubs;
using Musically.API.Security;

namespace Musically.API.Game.Grains;

/// <summary>
/// [Layer 3] Grain-internal handler for Stage display, room options, moderation, and round queue turns on <see cref="RoomGrain"/>.
/// </summary>
[EngineLayer(EngineTier.Host, "Orleans RoomGrain Stage/Options/Moderation/Queue turn handler")]
internal sealed class RoomGrainEdgeHandler(
    ConnectionBindingRegistry connectionBindings,
    RoomBroadcaster broadcaster,
    ActiveRoomRegistry activeRooms,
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
            timeProvider.GetUtcNow());

        switch (outcome)
        {
            case ExistingDisplayTokenValid existing:
                return existing.Result;

            case RotatedDisplayToken rotated:
                if (rotated.RevokedConnectionIds.Length > 0)
                {
                    string displayGroup = RoomDomainRules.DisplayGroup(rotated.RoomCode);
                    foreach (string revokedId in rotated.RevokedConnectionIds)
                    {
                        connectionBindings.TryRemove(revokedId, out _);
                        await broadcaster.Client(revokedId).DisplayTokenRevoked(rotated.RoomCode);
                        await broadcaster.RemoveFromGroupAsync(revokedId, displayGroup, CancellationToken.None);
                    }
                    await broadcaster.Host(rotated.RoomCode)
                        .DisplayConnectionCountUpdated(state.DisplayConnectionIds.Count);
                }

                return rotated.Result;

            default:
                throw new InvalidOperationException($"Unexpected display token outcome: {outcome.GetType().Name}.");
        }
    }

    public async Task<RoomSyncSnapshotDto> JoinRoomAsDisplayAsync(
        RoomRuntimeState state,
        string displayToken,
        string connectionId)
    {
        RoomSyncSnapshotDto snapshot = StageDisplayDecisions.DecideJoinDisplay(
            state,
            displayToken,
            connectionId,
            timeProvider.GetUtcNow());
        connectionBindings.Set(connectionId, new ConnectionBinding(state.RoomCode, ConnectionRole.Display, PlayerSessionId: null));
        await broadcaster.Host(state.RoomCode).DisplayConnectionCountUpdated(state.DisplayConnectionIds.Count);
        return snapshot;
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
            timeProvider.GetUtcNow());

        string playersGroup = RoomDomainRules.PlayersGroup(dispatch.RoomCode);
        foreach (string connId in dispatch.EvictedConnectionIds)
        {
            connectionBindings.TryRemove(connId, out _);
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
        return QueueValidationHelpers.SearchPoolMatches(state, plan, poolIds, trimmedQuery, clampedLimit);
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
        return DispatchQueueMutationAsync(state, dispatch);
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

    public static void EnsureHostCanAddRound(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken)
    {
        HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);
        QueueRoundPlanDecisions.EnsureCanMutateRoundPlans(state);
        if (state.TotalRounds >= QueueRoundPlanDecisions.MaxTotalRounds)
        {
            throw new InvalidOperationException($"Cannot add another round (maximum is {QueueRoundPlanDecisions.MaxTotalRounds} rounds).");
        }
    }

    public Task<RoomQueueDto> AddGameRoundAsync(
        RoomRuntimeState state,
        AddGameRoundRequest request,
        Action syncTickTimer)
    {
        RoundPlanMutationDispatch dispatch = QueueRoundPlanDecisions.DecideAddGameRound(
            state,
            request.HostUserId,
            request.HostToken,
            request.ProviderType,
            request.ExternalPlaylistId,
            request.PlaylistName,
            request.SongCount,
            request.ResolvedTracks,
            request.DistinctIds,
            timeProvider.GetUtcNow(),
            request.ExpectedQueueRevision);

        syncTickTimer();
        return DispatchRoundPlanMutationAsync(state, dispatch);
    }

    public Task<RoomQueueDto> RemoveGameRoundAsync(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        Action syncTickTimer)
    {
        RoundPlanMutationDispatch dispatch = QueueRoundPlanDecisions.DecideRemoveGameRound(
            state,
            hostUserId,
            hostToken,
            gameRoundNumber,
            timeProvider.GetUtcNow());

        syncTickTimer();
        return DispatchRoundPlanMutationAsync(state, dispatch);
    }

    private async Task<RoomQueueDto> DispatchRoundPlanMutationAsync(
        RoomRuntimeState state,
        RoundPlanMutationDispatch dispatch)
    {
        IGameClient host = broadcaster.Host(dispatch.RoomCode);
        await host.RoomQueueUpdated(dispatch.Queue);
        await host.HostUpNextUpdated(state.BuildHostUpNextSong());

        IGameClient clients = broadcaster.Room(dispatch.RoomCode);
        if (dispatch.UpdatedContext is not null)
        {
            await clients.SongContextUpdated(dispatch.UpdatedContext);
        }

        if (dispatch.TransitionedToFinished)
        {
            if (dispatch.FinishedSummary is not null)
            {
                await clients.StageSummaryUpdated(dispatch.FinishedSummary);
            }

            IReadOnlyList<PlayerSummaryDto> finalLeaderboard = state.BuildTopLeaderboard(RoomDomainRules.MaxLeaderboardEntries);
            await clients.GameEnded(state.TotalRounds, finalLeaderboard);
            if (activeRooms.EventSink is not null)
            {
                await activeRooms.EventSink.DrainAsync(CancellationToken.None);
            }
        }

        return dispatch.Queue;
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
            timeProvider.GetUtcNow(),
            request.ExpectedQueueRevision);

        syncTickTimer();
        return DispatchQueueMutationAsync(state, dispatch);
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

    private async Task<RoomQueueDto> DispatchQueueMutationAsync(RoomRuntimeState state, QueueMutationDispatch dispatch)
    {
        IGameClient host = broadcaster.Host(dispatch.RoomCode);
        await host.RoomQueueUpdated(dispatch.UpdatedQueue);
        await host.HostUpNextUpdated(state.BuildHostUpNextSong());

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
                if (activeRooms.EventSink is not null)
                {
                    await activeRooms.EventSink.DrainAsync(CancellationToken.None);
                }
            }
        }

        return dispatch.UpdatedQueue;
    }
}
