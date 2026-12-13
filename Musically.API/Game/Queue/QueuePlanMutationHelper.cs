using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Hubs;
using Musically.API.Music;
using Musically.API.Persistence.Rooms;

namespace Musically.API.Game.Queue;

internal static class QueuePlanMutationHelper
{
    public static QueueMutationDispatch DecideReorder(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        IReadOnlyList<Guid> orderedUpcomingTrackIds)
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
        plan.QueuedTrackIds = nextQueue;
        return new QueueMutationDispatch(
            state.RoomCode,
            plan.ToSpec(),
            QueueValidationHelpers.BuildRoomQueueUnderLock(state));
    }

    public static QueueMutationDispatch DecideReplace(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        int songNumber,
        Guid replacementTrackId)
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

        plan.QueuedTrackIds[songNumber - 1] = replacementTrackId;
        return new QueueMutationDispatch(
            state.RoomCode,
            plan.ToSpec(),
            QueueValidationHelpers.BuildRoomQueueUnderLock(state));
    }

    public static QueueMutationDispatch DecideAdd(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        Guid trackId)
    {
        HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);
        RoomRoundPlanState plan = QueueValidationHelpers.RequireRoundPlanUnderLock(state, gameRoundNumber);
        QueueValidationHelpers.ValidateTrackInRoundPool(plan, trackId);
        QueueValidationHelpers.EnsureRoundEditableUnderLock(
            state,
            plan,
            gameRoundNumber,
            $"Round {gameRoundNumber} is already completed and cannot accept new songs.");

        if (plan.QueuedTrackIds.Count >= GameGroupNames.MaxSongsPerRound ||
            plan.EffectiveSongsCount >= GameGroupNames.MaxSongsPerRound)
        {
            throw new InvalidOperationException($"Round {gameRoundNumber} has reached the maximum of {GameGroupNames.MaxSongsPerRound} songs.");
        }

        if (plan.QueuedTrackIds.Contains(trackId))
        {
            throw new InvalidOperationException($"That song is already queued in Round {gameRoundNumber}.");
        }

        plan.QueuedTrackIds.Add(trackId);
        plan.EffectiveSongsCount = plan.QueuedTrackIds.Count;
        plan.ConfiguredSongsCount = Math.Max(plan.ConfiguredSongsCount, plan.EffectiveSongsCount);
        if (plan.PlaylistTrackIds is { Count: > 0 })
        {
            plan.IsCappedToPlaylist = plan.PlaylistTrackIds.Count < plan.ConfiguredSongsCount;
        }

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
            QueueValidationHelpers.BuildRoomQueueUnderLock(state),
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

        plan.QueuedTrackIds.RemoveAt(songNumber - 1);
        plan.EffectiveSongsCount = plan.QueuedTrackIds.Count;
        plan.ConfiguredSongsCount = plan.EffectiveSongsCount;
        plan.IsCappedToPlaylist = plan.PlaylistTrackIds is { Count: > 0 } &&
            plan.PlaylistTrackIds.Count < plan.ConfiguredSongsCount;

        (SongContextDto? songContext, ShrinkFinalizedRoundDispatch? shrinkFinalized) =
            QueueOutcomeBuilder.BuildSongContextAndMaybeFinalizeOnShrink(state, plan, nowUtc);

        return new QueueMutationDispatch(
            state.RoomCode,
            plan.ToSpec(),
            QueueValidationHelpers.BuildRoomQueueUnderLock(state),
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
        int maxAllowed = Math.Clamp(Math.Max(minAllowed, distinctPoolCount), minAllowed, GameGroupNames.MaxSongsPerRound);

        if (targetSongCount < minAllowed || targetSongCount > maxAllowed)
        {
            throw new InvalidOperationException(
                $"Round {gameRoundNumber} song count must be between {minAllowed} and {maxAllowed}.");
        }

        if (targetSongCount > plan.QueuedTrackIds.Count)
        {
            int needed = targetSongCount - plan.QueuedTrackIds.Count;
            HashSet<Guid> alreadyInRound = [.. plan.QueuedTrackIds];
            List<Guid> unusedPool = plan.PlaylistTrackIds is { Count: > 0 }
                ? plan.PlaylistTrackIds.Distinct().Where(id => !alreadyInRound.Contains(id)).ToList()
                : [];

            if (unusedPool.Count < needed)
            {
                throw new InvalidOperationException(
                    $"Only {unusedPool.Count} unused song(s) remain in Round {gameRoundNumber}'s playlist.");
            }

            HashSet<Guid> usedInOtherRounds = QueueValidationHelpers.CollectUsedTrackIdsInOtherRounds(state, gameRoundNumber);
            plan.QueuedTrackIds.AddRange(RoomQueuePlanner.MaterializeRoundQueue(unusedPool, needed, usedInOtherRounds));
        }
        else if (targetSongCount < plan.QueuedTrackIds.Count)
        {
            // Shrink from the bottom, keeping locked and earlier upcoming slots intact
            plan.QueuedTrackIds.RemoveRange(targetSongCount, plan.QueuedTrackIds.Count - targetSongCount);
        }

        plan.EffectiveSongsCount = plan.QueuedTrackIds.Count;
        plan.ConfiguredSongsCount = plan.EffectiveSongsCount;
        plan.IsCappedToPlaylist = plan.PlaylistTrackIds is { Count: > 0 } &&
            plan.PlaylistTrackIds.Count < plan.ConfiguredSongsCount;

        (SongContextDto? songContext, ShrinkFinalizedRoundDispatch? shrinkFinalized) =
            QueueOutcomeBuilder.BuildSongContextAndMaybeFinalizeOnShrink(state, plan, nowUtc);

        return new QueueMutationDispatch(
            state.RoomCode,
            plan.ToSpec(),
            QueueValidationHelpers.BuildRoomQueueUnderLock(state),
            songContext,
            shrinkFinalized);
    }

    public static QueueMutationDispatch DecideShuffle(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber)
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
        plan.QueuedTrackIds = nextQueue;

        return new QueueMutationDispatch(
            state.RoomCode,
            plan.ToSpec(),
            QueueValidationHelpers.BuildRoomQueueUnderLock(state));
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
        Guid[] distinctIds)
    {
        HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);
        RoomRoundPlanState plan = QueueValidationHelpers.EnsureRoundUnstartedUnderLock(state, gameRoundNumber);

        foreach (ResolvedMusicTrack resolved in resolvedList)
        {
            state.TrackMetadataById[resolved.TrackId] = resolved.ToSelectedTrack();
        }

        HashSet<Guid> usedInOtherRounds = QueueValidationHelpers.CollectUsedTrackIdsInOtherRounds(state, gameRoundNumber);
        int configuredSongs = Math.Clamp(plan.ConfiguredSongsCount, 1, GameGroupNames.MaxSongsPerRound);
        int effectiveSongs = Math.Min(configuredSongs, distinctIds.Length);
        bool isCapped = distinctIds.Length < configuredSongs;
        List<Guid> nextQueue = RoomQueuePlanner.MaterializeRoundQueue(distinctIds, effectiveSongs, usedInOtherRounds);

        plan.ProviderType = normalizedProvider;
        plan.ExternalPlaylistId = normalizedPlaylistId;
        plan.PlaylistName = normalizedPlaylistName;
        plan.PlaylistTrackIds = distinctIds;
        plan.EffectiveSongsCount = nextQueue.Count;
        plan.IsCappedToPlaylist = isCapped;
        plan.QueuedTrackIds = nextQueue;

        return new QueueMutationDispatch(
            state.RoomCode,
            plan.ToSpec(),
            QueueValidationHelpers.BuildRoomQueueUnderLock(state));
    }
}
