using Musically.API.Contracts;
using Musically.API.Game.Engine;

namespace Musically.API.Game;

/// <summary>
/// [Layer 0] Pure calculation helpers for team scoring: per-song <c>max(member song score)</c>,
/// round totals (sum of per-song maxes + member <c>AdjustPlayerScore</c> deltas, clamped &gt;= 0),
/// and unified 1-entity rankings across teams and solo players.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Pure team max-score and entity rollup helpers")]
public static class TeamScoringHelper
{
    public static int ComputeTeamSongScore(RoomRuntimeState state, Guid teamId, int gameRoundNumber, int songNumber)
    {
        if (!state.TeamsById.TryGetValue(teamId, out RoomTeamState? team))
        {
            return 0;
        }

        string key = RoomTeamState.SongKey(gameRoundNumber, songNumber);
        if (team.SongScoresByKey.TryGetValue(key, out int recorded))
        {
            return recorded;
        }

        return state.PlayersBySessionId.Values
            .Where(p => p.TeamId == teamId)
            .Select(p => p.CurrentSongScore)
            .DefaultIfEmpty(0)
            .Max();
    }

    public static void SnapshotCurrentSongTeamMaxScores(RoomRuntimeState state, int gameRoundNumber, int songNumber)
    {
        if (state.MatchSettings.CompetitionFormat != CompetitionFormat.Teams || state.TeamsById.Count == 0)
        {
            return;
        }

        string key = RoomTeamState.SongKey(gameRoundNumber, songNumber);
        string roundPrefix = $"{Math.Max(1, gameRoundNumber)}:";

        foreach (RoomTeamState team in state.TeamsById.Values)
        {
            int maxSong = state.PlayersBySessionId.Values
                .Where(p => p.TeamId == team.TeamId)
                .Select(p => p.CurrentSongScore)
                .DefaultIfEmpty(0)
                .Max();

            team.SongScoresByKey[key] = maxSong;
            team.RoundTotalsByRound[gameRoundNumber] = ComputeTeamRoundTotalFromState(team, gameRoundNumber, roundPrefix);
        }
    }

    public static int ComputeTeamBaseRoundTotal(RoomRuntimeState state, Guid teamId, int gameRoundNumber)
    {
        if (!state.TeamsById.TryGetValue(teamId, out RoomTeamState? team))
        {
            return 0;
        }

        string roundPrefix = $"{Math.Max(1, gameRoundNumber)}:";
        return ComputeTeamRoundTotalFromState(team, gameRoundNumber, roundPrefix);
    }

    public static int ComputeTeamRoundTotal(RoomRuntimeState state, Guid teamId, int gameRoundNumber)
    {
        if (!state.TeamsById.TryGetValue(teamId, out RoomTeamState? team))
        {
            return 0;
        }

        string roundPrefix = $"{Math.Max(1, gameRoundNumber)}:";
        int baseTotal = ComputeTeamRoundTotalFromState(team, gameRoundNumber, roundPrefix);
        int themeBonus = team.ThemeBonusByRound.GetValueOrDefault(gameRoundNumber, 0);
        return Math.Max(0, baseTotal + themeBonus);
    }

    public static int ComputeTeamGameTotal(RoomRuntimeState state, Guid teamId, int activeRoundNumber)
    {
        if (!state.TeamsById.TryGetValue(teamId, out RoomTeamState? team))
        {
            return 0;
        }

        HashSet<int> rounds = CollectKnownRounds(state, activeRoundNumber);
        int total = 0;
        foreach (int roundNumber in rounds)
        {
            int teamBaseRound = ComputeTeamBaseRoundTotal(state, teamId, roundNumber);
            int themeBonus = team.ThemeBonusByRound.GetValueOrDefault(roundNumber, 0);
            if (state.ScoringMode == ScoringMode.Relative)
            {
                int maxEntityRound = ComputeMaxEntityRoundScore(state, roundNumber);
                total += ScoreCalculator.CalculateRelativeGameScore(
                    teamBaseRound,
                    maxEntityRound,
                    state.Options.Scoring.RelativeRoundTargetPoints) + themeBonus;
            }
            else
            {
                total += teamBaseRound + themeBonus;
            }
        }

        return Math.Max(0, total);
    }

    public static int ComputeMaxEntityRoundScore(RoomRuntimeState state, int gameRoundNumber)
    {
        int max = 0;
        foreach (RoomTeamState team in state.TeamsById.Values)
        {
            int score = ComputeTeamBaseRoundTotal(state, team.TeamId, gameRoundNumber);
            if (score > max)
            {
                max = score;
            }
        }

        foreach (RoomPlayerState solo in state.PlayersBySessionId.Values.Where(p => !p.TeamId.HasValue))
        {
            int score = gameRoundNumber == state.CurrentGameRoundNumber
                ? solo.CurrentRoundScore
                : solo.RoundScoresByRound.GetValueOrDefault(gameRoundNumber, 0);
            if (score > max)
            {
                max = score;
            }
        }

        return max;
    }

    private static int ComputeTeamRoundTotalFromState(RoomTeamState team, int gameRoundNumber, string roundPrefix)
    {
        int songSum = 0;
        foreach ((string key, int score) in team.SongScoresByKey)
        {
            if (key.StartsWith(roundPrefix, StringComparison.Ordinal))
            {
                songSum += score;
            }
        }

        int adj = team.RoundAdjustmentsByRound.GetValueOrDefault(gameRoundNumber, 0);
        return Math.Max(0, songSum + adj);
    }

    private static HashSet<int> CollectKnownRounds(RoomRuntimeState state, int activeRoundNumber)
    {
        HashSet<int> rounds = [];
        if (activeRoundNumber > 0)
        {
            rounds.Add(activeRoundNumber);
        }

        foreach (RoomRoundPlanState plan in state.RoundPlans)
        {
            if (plan.IsCompleted || plan.PlayedSongsCount > 0)
            {
                rounds.Add(plan.GameRoundNumber);
            }
        }

        foreach (RoomTeamState team in state.TeamsById.Values)
        {
            foreach (int r in team.RoundTotalsByRound.Keys)
            {
                rounds.Add(r);
            }

            foreach (int r in team.RoundAdjustmentsByRound.Keys)
            {
                rounds.Add(r);
            }

            foreach (int r in team.ThemeBonusByRound.Keys)
            {
                rounds.Add(r);
            }
        }

        return rounds;
    }
}
