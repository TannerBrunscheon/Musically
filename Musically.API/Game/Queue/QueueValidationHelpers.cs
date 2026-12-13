using Musically.API.Contracts;
using Musically.API.Persistence.RoomState;

namespace Musically.API.Game.Queue;

internal static class QueueValidationHelpers
{
    public static RoomRoundPlanState RequireRoundPlanUnderLock(RoomRuntimeState state, int gameRoundNumber)
    {
        RoomRoundPlanState? plan = state.GetRoundPlan(gameRoundNumber);
        return plan ?? throw new InvalidOperationException($"Round {gameRoundNumber} configuration was not found.");
    }

    public static RoomRoundPlanState EnsureRoundUnstartedUnderLock(RoomRuntimeState state, int gameRoundNumber)
    {
        RoomRoundPlanState plan = RequireRoundPlanUnderLock(state, gameRoundNumber);
        if (state.Status == RoomStatus.Finished ||
            plan.IsCompleted ||
            plan.PlayedSongsCount > 0 ||
            (state.CurrentGameRoundNumber > 0 && plan.GameRoundNumber <= state.CurrentGameRoundNumber))
        {
            throw new InvalidOperationException($"Round {gameRoundNumber} has already started and its playlist can no longer be changed.");
        }

        return plan;
    }

    public static void EnsureRoundEditableUnderLock(
        RoomRuntimeState state,
        RoomRoundPlanState plan,
        int gameRoundNumber,
        string errorMessage)
    {
        if (state.Status == RoomStatus.Finished ||
            plan.IsCompleted ||
            plan.GameRoundNumber < state.CurrentGameRoundNumber ||
            (plan.GameRoundNumber == state.CurrentGameRoundNumber && state.Status == RoomStatus.RoundSummary))
        {
            throw new InvalidOperationException(errorMessage);
        }
    }

    public static void ValidateTrackInRoundPool(RoomRoundPlanState plan, Guid trackId)
    {
        if (plan.PlaylistTrackIds is not { Count: > 0 } || !plan.PlaylistTrackIds.Contains(trackId))
        {
            throw new InvalidOperationException(
                $"Track is not part of Round {plan.GameRoundNumber}'s assigned playlist.");
        }
    }

    public static int GetLockedSlotCountUnderLock(RoomRuntimeState state, RoomRoundPlanState plan)
    {
        if (state.Status == RoomStatus.Finished ||
            plan.IsCompleted ||
            plan.GameRoundNumber < state.CurrentGameRoundNumber)
        {
            return plan.QueuedTrackIds.Count;
        }

        if (plan.GameRoundNumber == state.CurrentGameRoundNumber && state.CurrentGameRoundNumber > 0)
        {
            int locked = Math.Max(state.CurrentSongNumber, plan.PlayedSongsCount);
            return Math.Clamp(locked, 0, plan.QueuedTrackIds.Count);
        }

        return 0;
    }

    public static HashSet<Guid> CollectUsedTrackIdsInOtherRounds(RoomRuntimeState state, int excludedRoundNumber)
    {
        HashSet<Guid> usedInOtherRounds = [];
        foreach (RoomRoundPlanState other in state.RoundPlans)
        {
            if (other.GameRoundNumber != excludedRoundNumber)
            {
                foreach (Guid id in other.QueuedTrackIds)
                {
                    usedInOtherRounds.Add(id);
                }
            }
        }

        return usedInOtherRounds;
    }

    public static bool IsExactMultisetPermutation(IReadOnlyList<Guid> expected, IReadOnlyList<Guid> actual)
    {
        if (expected.Count != actual.Count)
        {
            return false;
        }

        Dictionary<Guid, int> counts = new(expected.Count);
        foreach (Guid id in expected)
        {
            counts[id] = counts.TryGetValue(id, out int existing) ? existing + 1 : 1;
        }

        foreach (Guid id in actual)
        {
            if (!counts.TryGetValue(id, out int remaining) || remaining <= 0)
            {
                return false;
            }

            counts[id] = remaining - 1;
        }

        return true;
    }

    public static void CollectMissingTrackIdsUnderLock(
        RoomRuntimeState state,
        List<Guid> missingIds,
        bool includePools)
    {
        HashSet<Guid> seen = [];
        foreach (RoomRoundPlanState plan in state.RoundPlans)
        {
            foreach (Guid id in plan.QueuedTrackIds)
            {
                if (!state.TrackMetadataById.ContainsKey(id) && seen.Add(id))
                {
                    missingIds.Add(id);
                }
            }

            if (includePools && plan.PlaylistTrackIds is { Count: > 0 })
            {
                foreach (Guid id in plan.PlaylistTrackIds)
                {
                    if (!state.TrackMetadataById.ContainsKey(id) && seen.Add(id))
                    {
                        missingIds.Add(id);
                    }
                }
            }
        }
    }

    public static RoomQueueDto BuildRoomQueueUnderLock(RoomRuntimeState state)
    {
        List<RoundQueueGroupDto> rounds = new(state.RoundPlans.Count);
        foreach (RoomRoundPlanState plan in state.RoundPlans.OrderBy(p => p.GameRoundNumber))
        {
            bool isStarted = state.CurrentGameRoundNumber > 0 &&
                (plan.GameRoundNumber <= state.CurrentGameRoundNumber || plan.PlayedSongsCount > 0 || plan.IsCompleted);
            bool isCompleted = plan.IsCompleted ||
                state.Status == RoomStatus.Finished ||
                (state.CurrentGameRoundNumber > 0 && plan.GameRoundNumber < state.CurrentGameRoundNumber) ||
                (plan.GameRoundNumber == state.CurrentGameRoundNumber && state.Status == RoomStatus.RoundSummary);

            List<QueuedSongSlotDto> slots = new(plan.QueuedTrackIds.Count);
            for (int idx = 0; idx < plan.QueuedTrackIds.Count; idx++)
            {
                int songNum = idx + 1;
                Guid trackId = plan.QueuedTrackIds[idx];
                state.TrackMetadataById.TryGetValue(trackId, out SelectedTrack? meta);

                string slotStatus = ResolveSlotStatus(state, plan, isCompleted, songNum);
                slots.Add(new QueuedSongSlotDto(
                    songNum,
                    trackId,
                    meta?.CleanTitle ?? $"Track {songNum}",
                    meta?.ArtistName ?? "Unknown Artist",
                    meta?.AlbumArtUrl,
                    slotStatus));
            }

            HashSet<Guid> queuedSet = [.. plan.QueuedTrackIds];
            int remainingPoolTracksCount = plan.PlaylistTrackIds is { Count: > 0 }
                ? plan.PlaylistTrackIds.Distinct().Count(id => !queuedSet.Contains(id))
                : 0;

            rounds.Add(new RoundQueueGroupDto(
                plan.GameRoundNumber,
                plan.ProviderType,
                plan.ExternalPlaylistId,
                plan.PlaylistName,
                plan.ConfiguredSongsCount,
                plan.EffectiveSongsCount,
                plan.IsCappedToPlaylist,
                isStarted,
                isCompleted,
                slots,
                remainingPoolTracksCount));
        }

        return new RoomQueueDto(
            state.RoomCode,
            state.CurrentGameRoundNumber,
            state.CurrentSongNumber,
            rounds);
    }

    private static string ResolveSlotStatus(
        RoomRuntimeState state,
        RoomRoundPlanState plan,
        bool isCompleted,
        int songNum)
    {
        if (isCompleted)
        {
            return "played";
        }

        if (plan.GameRoundNumber != state.CurrentGameRoundNumber || state.CurrentGameRoundNumber <= 0)
        {
            return "upcoming";
        }

        if (songNum < state.CurrentSongNumber)
        {
            return "played";
        }

        if (songNum == state.CurrentSongNumber)
        {
            return state.Status is RoomStatus.Buffering or RoomStatus.Playing or RoomStatus.Paused
                ? "playing"
                : "played";
        }

        return "upcoming";
    }
}
