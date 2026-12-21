using Musically.API.Contracts;
using Musically.API.Game.Engine;

namespace Musically.API.Game;

/// <summary>
/// [Layer 0] Authoritative per-room total-score recomputation helper across Absolute and Relative scoring modes.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Room total-score recomputation extensions")]
public static class RoomScoringExtensions
{
    public static void RecomputeAllGameScores(this RoomRuntimeState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        if (state.ScoringMode == ScoringMode.Absolute)
        {
            foreach (RoomPlayerState player in state.PlayersBySessionId.Values)
            {
                int sum = 0;
                foreach (int pts in player.RoundScoresByRound.Values)
                {
                    sum += pts;
                }

                player.TotalScore = Math.Max(0, sum);
            }

            return;
        }

        HashSet<int> rounds = [];
        foreach (RoomPlayerState player in state.PlayersBySessionId.Values)
        {
            foreach (int r in player.RoundScoresByRound.Keys)
            {
                rounds.Add(r);
            }
        }

        Dictionary<string, int> totals = new(state.PlayersBySessionId.Count, StringComparer.Ordinal);
        foreach (string sid in state.PlayersBySessionId.Keys)
        {
            totals[sid] = 0;
        }

        int targetPoints = state.Options.Scoring.RelativeRoundTargetPoints;
        foreach (int roundNumber in rounds)
        {
            int maxRoundScore = 0;
            foreach (RoomPlayerState player in state.PlayersBySessionId.Values)
            {
                if (player.RoundScoresByRound.TryGetValue(roundNumber, out int pts) && pts > maxRoundScore)
                {
                    maxRoundScore = pts;
                }
            }

            foreach (RoomPlayerState player in state.PlayersBySessionId.Values)
            {
                int pts = player.RoundScoresByRound.GetValueOrDefault(roundNumber, 0);
                totals[player.PlayerSessionId] += ScoreCalculator.CalculateRelativeGameScore(pts, maxRoundScore, targetPoints);
            }
        }

        foreach (RoomPlayerState player in state.PlayersBySessionId.Values)
        {
            player.TotalScore = totals[player.PlayerSessionId];
        }
    }
}
