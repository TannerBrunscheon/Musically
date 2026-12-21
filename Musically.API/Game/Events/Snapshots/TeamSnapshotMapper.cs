using Musically.API.Game.Engine;

namespace Musically.API.Game.Events;

/// <summary>
/// [Layer 0] Snapshot capture and restore helper for <see cref="RoomTeamState"/> entries.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Team snapshot mapper")]
public static class TeamSnapshotMapper
{
    public static RoomTeamSnapshot[] Capture(RoomRuntimeState state) =>
        state.TeamsById.Values
            .Select(t => new RoomTeamSnapshot(
                t.TeamId,
                t.Name,
                t.TeamCode,
                t.CreatedAtUtc,
                new Dictionary<string, int>(t.SongScoresByKey, StringComparer.Ordinal),
                new Dictionary<int, int>(t.RoundAdjustmentsByRound),
                new Dictionary<int, int>(t.RoundTotalsByRound),
                t.ThemeBonusByRound.Count > 0 ? new Dictionary<int, int>(t.ThemeBonusByRound) : null))
            .ToArray();

    public static void Restore(RoomRuntimeState state, RoomTeamSnapshot[]? teams)
    {
        state.TeamsById.Clear();
        state.TeamIdByCode.Clear();
        if (teams is not { Length: > 0 })
        {
            return;
        }

        foreach (RoomTeamSnapshot t in teams)
        {
            RoomTeamState restoredTeam = new()
            {
                TeamId = t.TeamId,
                Name = t.Name,
                TeamCode = t.TeamCode,
                CreatedAtUtc = t.CreatedAtUtc
            };
            foreach ((string k, int v) in t.SongScoresByKey)
            {
                restoredTeam.SongScoresByKey[k] = v;
            }
            foreach ((int r, int v) in t.RoundAdjustmentsByRound)
            {
                restoredTeam.RoundAdjustmentsByRound[r] = v;
            }
            foreach ((int r, int v) in t.RoundTotalsByRound)
            {
                restoredTeam.RoundTotalsByRound[r] = v;
            }
            if (t.ThemeBonusByRound is { Count: > 0 })
            {
                foreach ((int r, int bonus) in t.ThemeBonusByRound)
                {
                    restoredTeam.ThemeBonusByRound[r] = bonus;
                }
            }
            state.TeamsById[restoredTeam.TeamId] = restoredTeam;
            state.TeamIdByCode[restoredTeam.TeamCode] = restoredTeam.TeamId;
        }
    }
}
