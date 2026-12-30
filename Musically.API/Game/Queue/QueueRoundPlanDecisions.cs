using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Events;
using Musically.API.Game.Shared;

namespace Musically.API.Game.Queue;

/// <summary>
/// [Layer 2] Pure decision result for adding or removing a future unstarted game round mid-game.
/// </summary>
[EngineLayer(EngineTier.Feature)]
internal sealed record RoundPlanMutationDispatch(
    string RoomCode,
    RoomQueueDto Queue,
    SongContextDto? UpdatedContext,
    bool TransitionedToFinished,
    SummaryDetailsDto? FinishedSummary = null);

/// <summary>
/// [Layer 2] Pure game-round plan add/remove guards and mutations enforcing #48 invariants.
/// </summary>
[EngineLayer(EngineTier.Feature, "Pure dynamic game-round add/remove decisions")]
internal static class QueueRoundPlanDecisions
{
    public const int MaxTotalRounds = 20;

    public static void EnsureCanMutateRoundPlans(RoomRuntimeState state)
    {
        if (state.IsFinished)
        {
            throw new InvalidOperationException("Cannot modify game rounds after the game has finished.");
        }

        bool isOnFinalRoundSummary =
            state.Status == RoomStatus.RoundSummary &&
            state.CurrentGameRoundNumber >= state.TotalRounds;
        if (isOnFinalRoundSummary)
        {
            throw new InvalidOperationException("Cannot modify game rounds during the final Round Summary wrap-up.");
        }
    }

    public static RoundPlanMutationDispatch DecideAddGameRound(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        string normalizedProvider,
        string? normalizedPlaylistId,
        string? normalizedPlaylistName,
        int requestedSongCount,
        IReadOnlyList<SelectedTrack> resolvedTracks,
        Guid[] distinctIds,
        DateTimeOffset? nowUtc = null,
        long? expectedQueueRevision = null)
    {
        HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);
        if (expectedQueueRevision.HasValue && expectedQueueRevision.Value != state.QueueRevision)
        {
            throw new InvalidOperationException(
                "The game queue was modified by another action. Please review the latest queue and try again.");
        }

        EnsureCanMutateRoundPlans(state);

        if (state.TotalRounds >= MaxTotalRounds)
        {
            throw new InvalidOperationException($"Cannot add another round (maximum is {MaxTotalRounds} rounds).");
        }

        if (distinctIds.Length == 0)
        {
            throw new InvalidOperationException("Selected playlist has no playable tracks.");
        }

        int newGameRoundNumber = state.RoundPlans.Count > 0
            ? state.RoundPlans.Max(p => p.GameRoundNumber) + 1
            : state.TotalRounds + 1;
        int newTotalRounds = Math.Max(state.TotalRounds + 1, newGameRoundNumber);

        HashSet<Guid> usedInOtherRounds = [];
        foreach (RoomRoundPlanState existing in state.RoundPlans)
        {
            foreach (Guid id in existing.QueuedTrackIds)
            {
                usedInOtherRounds.Add(id);
            }
        }

        int configuredSongs = Math.Clamp(requestedSongCount, 1, RoomDomainRules.MaxSongsPerRound);
        int effectiveSongs = Math.Min(configuredSongs, distinctIds.Length);
        bool isCapped = distinctIds.Length < configuredSongs;
        List<Guid> nextQueue = RoomQueuePlanner.MaterializeRoundQueue(distinctIds, effectiveSongs, usedInOtherRounds);

        state.RecordAndApplyEvent(
            new RoundPlanAddedEvent(
                newGameRoundNumber,
                newTotalRounds,
                normalizedProvider,
                normalizedPlaylistId,
                normalizedPlaylistName,
                distinctIds,
                nextQueue,
                configuredSongs,
                nextQueue.Count,
                isCapped,
                resolvedTracks),
            nowUtc ?? DateTimeOffset.UtcNow);

        return new RoundPlanMutationDispatch(
            state.RoomCode,
            state.BuildRoomQueue(),
            BuildCurrentSongContextOrNull(state),
            TransitionedToFinished: false);
    }

    public static RoundPlanMutationDispatch DecideRemoveGameRound(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        DateTimeOffset? nowUtc = null)
    {
        HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);
        EnsureCanMutateRoundPlans(state);

        RoomRoundPlanState? target = state.GetRoundPlan(gameRoundNumber);
        if (target is null)
        {
            throw new InvalidOperationException($"Game round {gameRoundNumber} does not exist.");
        }

        if (state.TotalRounds <= 1 || state.RoundPlans.Count <= 1)
        {
            throw new InvalidOperationException("Cannot remove the final remaining round.");
        }

        int newTotalRounds = state.TotalRounds - 1;
        if (newTotalRounds < state.CurrentGameRoundNumber)
        {
            throw new InvalidOperationException("Cannot reduce total rounds below the current game round.");
        }

        bool isStarted = target.IsCompleted ||
            target.PlayedSongsCount > 0 ||
            (state.CurrentGameRoundNumber > 0 && target.GameRoundNumber <= state.CurrentGameRoundNumber);
        if (isStarted)
        {
            throw new InvalidOperationException($"Game round {gameRoundNumber} has already started or completed and cannot be removed.");
        }

        bool finishesActiveRoundSummary =
            state.Status == RoomStatus.RoundSummary &&
            state.CurrentGameRoundNumber >= newTotalRounds;

        RoomStatus? nextStatus = finishesActiveRoundSummary ? RoomStatus.Finished : null;
        state.RecordAndApplyEvent(
            new RoundPlanRemovedEvent(gameRoundNumber, newTotalRounds, nextStatus),
            nowUtc ?? DateTimeOffset.UtcNow);

        return new RoundPlanMutationDispatch(
            state.RoomCode,
            state.BuildRoomQueue(),
            finishesActiveRoundSummary ? null : BuildCurrentSongContextOrNull(state),
            TransitionedToFinished: finishesActiveRoundSummary,
            FinishedSummary: finishesActiveRoundSummary ? state.LastSummaryDetails : null);
    }

    private static SongContextDto? BuildCurrentSongContextOrNull(RoomRuntimeState state)
    {
        if (state.CurrentGameRoundNumber <= 0)
        {
            return null;
        }

        RoomRoundPlanState? activePlan = state.GetRoundPlan(state.CurrentGameRoundNumber);
        int effectiveSongs = activePlan?.EffectiveSongsCount ?? state.SongsPerRound;
        bool hidePlaylistNames = state.Options.Theme?.HidePlaylistNames ?? true;
        return new SongContextDto(
            state.CurrentRound?.RoundId ?? Guid.Empty,
            state.CurrentGameRoundNumber,
            state.TotalRounds,
            Math.Max(1, state.CurrentSongNumber),
            effectiveSongs,
            hidePlaylistNames ? null : activePlan?.PlaylistName,
            state.ScoringMode);
    }
}
