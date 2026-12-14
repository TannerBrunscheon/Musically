using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Events;
using Musically.API.Game.Shared;
using Musically.API.Music;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.RoomState;

namespace Musically.API.Game.Queue;

/// <summary>
/// [Layer 3] Pure queue mutation decision helper handling reorder, playlist swap, song replacement, and song count resize.
/// </summary>
[EngineLayer(EngineTier.Feature, "Pure round queue mutation decisions")]
internal static class QueuePlanMutationHelper
{
    public static QueueMutationDispatch DecideReorder(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        IReadOnlyList<Guid> orderedUpcomingTrackIds,
        DateTimeOffset? nowUtc = null)
    {
        HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);
        RoomRoundPlanState plan = QueueValidationHelpers.RequireRoundPlanUnderLock(state, gameRoundNumber);
        int lockedCount = QueueValidationHelpers.GetLockedSlotCountUnderLock(state, plan);
        if (lockedCount >= plan.QueuedTrackIds.Count)
        {
            throw new InvalidOperationException($"Round {gameRoundNumber} has no editable upcoming songs.");
        }

        List<Guid> currentUpcoming = plan.QueuedTrackIds.GetRange(lockedCount, plan.QueuedTrackIds.Count - lockedCount);
        if (!QueueValidationHelpers.IsExactMultisetPermutation(currentUpcoming, orderedUpcomingTrackIds))
        {
            throw new InvalidOperationException(
                $"Reordering is strictly within Round {gameRoundNumber}'s unlocked upcoming songs.");
        }

        List<Guid> nextQueue = new(plan.QueuedTrackIds.Count);
        for (int i = 0; i < lockedCount; i++)
        {
            nextQueue.Add(plan.QueuedTrackIds[i]);
        }

        nextQueue.AddRange(orderedUpcomingTrackIds);
        state.RecordAndApplyEvent(
            new RoundQueueUpdatedEvent(
                plan.GameRoundNumber,
                nextQueue,
                plan.ConfiguredSongsCount,
                plan.EffectiveSongsCount,
                plan.IsCappedToPlaylist),
            nowUtc ?? DateTimeOffset.UtcNow);
        return new QueueMutationDispatch(
            state.RoomCode,
            plan.ToSpec(),
            state.BuildRoomQueue());
    }

    public static QueueMutationDispatch DecideReplace(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        int songNumber,
        Guid replacementTrackId,
        DateTimeOffset? nowUtc = null)
    {
        HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);
        RoomRoundPlanState plan = QueueValidationHelpers.RequireRoundPlanUnderLock(state, gameRoundNumber);
        QueueValidationHelpers.ValidateTrackInRoundPool(plan, replacementTrackId);

        int lockedCount = QueueValidationHelpers.GetLockedSlotCountUnderLock(state, plan);
        if (songNumber < 1 || songNumber > plan.QueuedTrackIds.Count)
        {
            throw new InvalidOperationException($"Song slot {songNumber} does not exist in Round {gameRoundNumber}.");
        }

        if (songNumber <= lockedCount)
        {
            throw new InvalidOperationException($"Song {songNumber} in Round {gameRoundNumber} is locked and cannot be replaced.");
        }

        for (int i = 0; i < plan.QueuedTrackIds.Count; i++)
        {
            if (i != songNumber - 1 && plan.QueuedTrackIds[i] == replacementTrackId)
            {
                throw new InvalidOperationException($"That song is already queued in Round {gameRoundNumber}.");
            }
        }

        List<Guid> nextQueue = [.. plan.QueuedTrackIds];
        nextQueue[songNumber - 1] = replacementTrackId;
        SelectedTrack[]? additionalTracks = state.TrackMetadataById.TryGetValue(replacementTrackId, out SelectedTrack? track)
            ? [track]
            : null;
        state.RecordAndApplyEvent(
            new RoundQueueUpdatedEvent(
                plan.GameRoundNumber,
                nextQueue,
                plan.ConfiguredSongsCount,
                plan.EffectiveSongsCount,
                plan.IsCappedToPlaylist,
                additionalTracks),
            nowUtc ?? DateTimeOffset.UtcNow);
        return new QueueMutationDispatch(
            state.RoomCode,
            plan.ToSpec(),
            state.BuildRoomQueue());
    }

    public static QueueMutationDispatch DecideAdd(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        Guid trackId,
        DateTimeOffset? nowUtc = null)
    {
        HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);
        RoomRoundPlanState plan = QueueValidationHelpers.RequireRoundPlanUnderLock(state, gameRoundNumber);
        QueueValidationHelpers.ValidateTrackInRoundPool(plan, trackId);
        QueueValidationHelpers.EnsureRoundEditableUnderLock(
            state,
            plan,
            gameRoundNumber,
            $"Round {gameRoundNumber} is already completed and cannot accept new songs.");

        if (plan.QueuedTrackIds.Count >= RoomDomainRules.MaxSongsPerRound ||
            plan.EffectiveSongsCount >= RoomDomainRules.MaxSongsPerRound)
        {
            throw new InvalidOperationException($"Round {gameRoundNumber} has reached the maximum of {RoomDomainRules.MaxSongsPerRound} songs.");
        }

        if (plan.QueuedTrackIds.Contains(trackId))
        {
            throw new InvalidOperationException($"That song is already queued in Round {gameRoundNumber}.");
        }

        List<Guid> nextQueue = [.. plan.QueuedTrackIds, trackId];
        int nextEffective = nextQueue.Count;
        int nextConfigured = Math.Max(plan.ConfiguredSongsCount, nextEffective);
        bool nextCapped = plan.PlaylistTrackIds is { Count: > 0 }
            ? plan.PlaylistTrackIds.Count < nextConfigured
            : plan.IsCappedToPlaylist;
        SelectedTrack[]? additionalTracks = state.TrackMetadataById.TryGetValue(trackId, out SelectedTrack? track)
            ? [track]
            : null;

        state.RecordAndApplyEvent(
            new RoundQueueUpdatedEvent(
                plan.GameRoundNumber,
                nextQueue,
                nextConfigured,
                nextEffective,
                nextCapped,
                additionalTracks),
            nowUtc ?? DateTimeOffset.UtcNow);

        SongContextDto? updatedSongContext = plan.GameRoundNumber == state.CurrentGameRoundNumber && state.CurrentRound is not null
            ? new SongContextDto(
                state.CurrentRound.RoundId,
                state.CurrentGameRoundNumber,
                state.TotalRounds,
                state.CurrentSongNumber,
                plan.EffectiveSongsCount,
                plan.PlaylistName,
                state.ScoringMode)
            : null;

        return new QueueMutationDispatch(
            state.RoomCode,
            plan.ToSpec(),
            state.BuildRoomQueue(),
            updatedSongContext);
    }

    public static QueueMutationDispatch DecideRemove(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        int songNumber,
        DateTimeOffset nowUtc)
    {
        HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);
        RoomRoundPlanState plan = QueueValidationHelpers.RequireRoundPlanUnderLock(state, gameRoundNumber);
        QueueValidationHelpers.EnsureRoundEditableUnderLock(
            state,
            plan,
            gameRoundNumber,
            $"Round {gameRoundNumber} is already completed and cannot be modified.");

        if (plan.QueuedTrackIds.Count <= 1)
        {
            throw new InvalidOperationException($"Round {gameRoundNumber} must keep at least 1 song.");
        }

        if (songNumber < 1 || songNumber > plan.QueuedTrackIds.Count)
        {
            throw new InvalidOperationException($"Song slot {songNumber} does not exist in Round {gameRoundNumber}.");
        }

        int lockedCount = QueueValidationHelpers.GetLockedSlotCountUnderLock(state, plan);
        if (songNumber <= lockedCount)
        {
            throw new InvalidOperationException($"Song {songNumber} in Round {gameRoundNumber} is locked and cannot be removed.");
        }

        List<Guid> nextQueue = [.. plan.QueuedTrackIds];
        nextQueue.RemoveAt(songNumber - 1);
        int nextEffective = nextQueue.Count;
        bool nextCapped = plan.PlaylistTrackIds is { Count: > 0 } &&
            plan.PlaylistTrackIds.Count < nextEffective;

        state.RecordAndApplyEvent(
            new RoundQueueUpdatedEvent(
                plan.GameRoundNumber,
                nextQueue,
                nextEffective,
                nextEffective,
                nextCapped),
            nowUtc);

        (SongContextDto? songContext, ShrinkFinalizedRoundDispatch? shrinkFinalized) =
            QueueOutcomeBuilder.BuildSongContextAndMaybeFinalizeOnShrink(state, plan, nowUtc);

        return new QueueMutationDispatch(
            state.RoomCode,
            plan.ToSpec(),
            state.BuildRoomQueue(),
            songContext,
            shrinkFinalized);
    }

    public static QueueMutationDispatch DecideSetSongCount(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        int targetSongCount,
        DateTimeOffset nowUtc)
    {
        HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);
        RoomRoundPlanState plan = QueueValidationHelpers.RequireRoundPlanUnderLock(state, gameRoundNumber);
        QueueValidationHelpers.EnsureRoundEditableUnderLock(
            state,
            plan,
            gameRoundNumber,
            $"Round {gameRoundNumber} is already completed and cannot be modified.");

        int lockedCount = QueueValidationHelpers.GetLockedSlotCountUnderLock(state, plan);
        int minAllowed = Math.Max(1, lockedCount);
        int distinctPoolCount = plan.PlaylistTrackIds is { Count: > 0 }
            ? plan.PlaylistTrackIds.Distinct().Count()
            : plan.QueuedTrackIds.Count;
        int maxAllowed = Math.Clamp(Math.Max(minAllowed, distinctPoolCount), minAllowed, RoomDomainRules.MaxSongsPerRound);

        if (targetSongCount < minAllowed || targetSongCount > maxAllowed)
        {
            throw new InvalidOperationException(
                $"Round {gameRoundNumber} song count must be between {minAllowed} and {maxAllowed}.");
        }

        List<Guid> nextQueue = [.. plan.QueuedTrackIds];
        List<SelectedTrack>? additionalTracks = null;
        if (targetSongCount > nextQueue.Count)
        {
            int needed = targetSongCount - nextQueue.Count;
            HashSet<Guid> alreadyInRound = [.. nextQueue];
            List<Guid> unusedPool = plan.PlaylistTrackIds is { Count: > 0 }
                ? plan.PlaylistTrackIds.Distinct().Where(id => !alreadyInRound.Contains(id)).ToList()
                : [];

            if (unusedPool.Count < needed)
            {
                throw new InvalidOperationException(
                    $"Only {unusedPool.Count} unused song(s) remain in Round {gameRoundNumber}'s playlist.");
            }

            HashSet<Guid> usedInOtherRounds = QueueValidationHelpers.CollectUsedTrackIdsInOtherRounds(state, gameRoundNumber);
            List<Guid> addedIds = RoomQueuePlanner.MaterializeRoundQueue(unusedPool, needed, usedInOtherRounds);
            nextQueue.AddRange(addedIds);
            foreach (Guid addedId in addedIds)
            {
                if (state.TrackMetadataById.TryGetValue(addedId, out SelectedTrack? addedTrack))
                {
                    additionalTracks ??= [];
                    additionalTracks.Add(addedTrack);
                }
            }
        }
        else if (targetSongCount < nextQueue.Count)
        {
            // Shrink from the bottom, keeping locked and earlier upcoming slots intact
            nextQueue.RemoveRange(targetSongCount, nextQueue.Count - targetSongCount);
        }

        int nextEffective = nextQueue.Count;
        bool nextCapped = plan.PlaylistTrackIds is { Count: > 0 } &&
            plan.PlaylistTrackIds.Count < nextEffective;

        state.RecordAndApplyEvent(
            new RoundQueueUpdatedEvent(
                plan.GameRoundNumber,
                nextQueue,
                nextEffective,
                nextEffective,
                nextCapped,
                additionalTracks),
            nowUtc);

        (SongContextDto? songContext, ShrinkFinalizedRoundDispatch? shrinkFinalized) =
            QueueOutcomeBuilder.BuildSongContextAndMaybeFinalizeOnShrink(state, plan, nowUtc);

        return new QueueMutationDispatch(
            state.RoomCode,
            plan.ToSpec(),
            state.BuildRoomQueue(),
            songContext,
            shrinkFinalized);
    }

    public static QueueMutationDispatch DecideShuffle(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        DateTimeOffset? nowUtc = null)
    {
        HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);
        RoomRoundPlanState plan = QueueValidationHelpers.RequireRoundPlanUnderLock(state, gameRoundNumber);
        QueueValidationHelpers.EnsureRoundEditableUnderLock(
            state,
            plan,
            gameRoundNumber,
            $"Round {gameRoundNumber} is already completed and cannot be shuffled.");

        int lockedCount = QueueValidationHelpers.GetLockedSlotCountUnderLock(state, plan);
        int upcomingCount = plan.QueuedTrackIds.Count - lockedCount;
        if (upcomingCount <= 0)
        {
            throw new InvalidOperationException($"Round {gameRoundNumber} has no upcoming songs to shuffle.");
        }

        HashSet<Guid> lockedSet = [];
        List<Guid> lockedPrefix = new(lockedCount);
        for (int i = 0; i < lockedCount; i++)
        {
            lockedPrefix.Add(plan.QueuedTrackIds[i]);
            lockedSet.Add(plan.QueuedTrackIds[i]);
        }

        List<Guid> previousUpcoming = plan.QueuedTrackIds.GetRange(lockedCount, upcomingCount);
        List<Guid> eligiblePool = plan.PlaylistTrackIds is { Count: > 0 }
            ? plan.PlaylistTrackIds.Distinct().Where(id => !lockedSet.Contains(id)).ToList()
            : [.. previousUpcoming];

        if (eligiblePool.Count == 0)
        {
            throw new InvalidOperationException($"Round {gameRoundNumber} has no available tracks to shuffle.");
        }

        HashSet<Guid> preferAvoid = [.. previousUpcoming];
        foreach (Guid id in QueueValidationHelpers.CollectUsedTrackIdsInOtherRounds(state, gameRoundNumber))
        {
            preferAvoid.Add(id);
        }

        List<Guid> regenerated = RoomQueuePlanner.MaterializeRoundQueue(eligiblePool, upcomingCount, preferAvoid);
        if (regenerated.Count == previousUpcoming.Count &&
            regenerated.Count > 1 &&
            regenerated.SequenceEqual(previousUpcoming))
        {
            (regenerated[0], regenerated[^1]) = (regenerated[^1], regenerated[0]);
        }

        List<Guid> nextQueue = new(lockedCount + regenerated.Count);
        nextQueue.AddRange(lockedPrefix);
        nextQueue.AddRange(regenerated);
        state.RecordAndApplyEvent(
            new RoundQueueUpdatedEvent(
                plan.GameRoundNumber,
                nextQueue,
                plan.ConfiguredSongsCount,
                plan.EffectiveSongsCount,
                plan.IsCappedToPlaylist),
            nowUtc ?? DateTimeOffset.UtcNow);

        return new QueueMutationDispatch(
            state.RoomCode,
            plan.ToSpec(),
            state.BuildRoomQueue());
    }

    public static QueueMutationDispatch DecideUpdatePlaylist(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        string normalizedProvider,
        string? normalizedPlaylistId,
        string? normalizedPlaylistName,
        IReadOnlyList<ResolvedMusicTrack> resolvedList,
        Guid[] distinctIds,
        DateTimeOffset? nowUtc = null)
    {
        HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);
        RoomRoundPlanState plan = QueueValidationHelpers.EnsureRoundUnstartedUnderLock(state, gameRoundNumber);

        SelectedTrack[] resolvedTracks = new SelectedTrack[resolvedList.Count];
        for (int i = 0; i < resolvedList.Count; i++)
        {
            resolvedTracks[i] = resolvedList[i].ToSelectedTrack();
        }

        HashSet<Guid> usedInOtherRounds = QueueValidationHelpers.CollectUsedTrackIdsInOtherRounds(state, gameRoundNumber);
        int configuredSongs = Math.Clamp(plan.ConfiguredSongsCount, 1, RoomDomainRules.MaxSongsPerRound);
        int effectiveSongs = Math.Min(configuredSongs, distinctIds.Length);
        bool isCapped = distinctIds.Length < configuredSongs;
        List<Guid> nextQueue = RoomQueuePlanner.MaterializeRoundQueue(distinctIds, effectiveSongs, usedInOtherRounds);

        state.RecordAndApplyEvent(
            new RoundPlaylistUpdatedEvent(
                plan.GameRoundNumber,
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

        return new QueueMutationDispatch(
            state.RoomCode,
            plan.ToSpec(),
            state.BuildRoomQueue());
    }
}
