using Musically.API.Game.Engine;

namespace Musically.API.Game;

/// <summary>
/// [Layer 0] Pure helper for materializing ordered per-round track queues from a round's playlist pool while
/// avoiding cross-round duplicates wherever the pool size permits.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Round track queue materialization helper")]
public static class RoomQueuePlanner
{
    public static List<Guid> MaterializeRoundQueue(
        IReadOnlyList<Guid> poolTrackIds,
        int targetCount,
        ISet<Guid>? usedAcrossRounds = null,
        Random? rng = null)
    {
        if (poolTrackIds is null || poolTrackIds.Count == 0 || targetCount <= 0)
        {
            return [];
        }

        Random random = rng ?? Random.Shared;
        List<Guid> distinctPool = poolTrackIds.Distinct().ToList();
        int desired = Math.Min(targetCount, distinctPool.Count);

        List<Guid> fresh = [];
        List<Guid> reused = [];
        foreach (Guid id in distinctPool)
        {
            if (usedAcrossRounds is not null && usedAcrossRounds.Contains(id))
            {
                reused.Add(id);
            }
            else
            {
                fresh.Add(id);
            }
        }

        Shuffle(fresh, random);
        Shuffle(reused, random);

        List<Guid> selected = new(desired);
        foreach (Guid id in fresh)
        {
            if (selected.Count >= desired)
            {
                break;
            }

            selected.Add(id);
        }

        foreach (Guid id in reused)
        {
            if (selected.Count >= desired)
            {
                break;
            }

            selected.Add(id);
        }

        if (usedAcrossRounds is not null)
        {
            foreach (Guid id in selected)
            {
                usedAcrossRounds.Add(id);
            }
        }

        return selected;
    }

    private static void Shuffle(List<Guid> items, Random rng)
    {
        for (int i = items.Count - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            (items[i], items[j]) = (items[j], items[i]);
        }
    }
}
