using Musically.API.Contracts;
using Musically.API.Game.Engine;

namespace Musically.API.Game.Queue;

/// <summary>
/// [Layer 2] Pure validation and indexing helpers for upcoming queue mutations and track search filters.
/// </summary>
[EngineLayer(EngineTier.Feature)]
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
        if (state.IsFinished ||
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
        if (state.IsFinished ||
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
        if (state.IsFinished ||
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

    public static IReadOnlyList<PlaylistTrackOptionDto> SearchPoolMatches(
        RoomRuntimeState state,
        RoomRoundPlanState plan,
        List<Guid> poolIds,
        string trimmedQuery,
        int clampedLimit)
    {
        HashSet<Guid> queuedSet = [.. plan.QueuedTrackIds];
        List<PlaylistTrackOptionDto> matches = [];

        foreach (Guid trackId in poolIds)
        {
            if (queuedSet.Contains(trackId) || !state.TrackMetadataById.TryGetValue(trackId, out SelectedTrack? track))
            {
                continue;
            }

            if (!string.IsNullOrEmpty(trimmedQuery) &&
                !track.CleanTitle.Contains(trimmedQuery, StringComparison.OrdinalIgnoreCase) &&
                !track.RawTitle.Contains(trimmedQuery, StringComparison.OrdinalIgnoreCase) &&
                !track.ArtistName.Contains(trimmedQuery, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            matches.Add(new PlaylistTrackOptionDto(
                track.TrackId,
                track.CleanTitle,
                track.ArtistName,
                track.AlbumArtUrl,
                AlreadyQueuedInRound: false));
        }

        return matches
            .OrderBy(t => t.CleanTitle, StringComparer.OrdinalIgnoreCase)
            .ThenBy(t => t.ArtistName, StringComparer.OrdinalIgnoreCase)
            .Take(clampedLimit)
            .ToArray();
    }
}
