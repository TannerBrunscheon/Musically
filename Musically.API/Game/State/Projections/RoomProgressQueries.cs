using Musically.API.Contracts;
using Musically.API.Game.Engine;

namespace Musically.API.Game;

/// <summary>
/// [Layer 0] Pure read-only player progress, cooldown, and early-end query helpers over <see cref="RoomRuntimeState"/>.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Read-only room progress & pacing query extensions")]
public static class RoomProgressQueries
{
    public static bool HasPlayerSolvedBoth(this RoomRuntimeState state, string normalizedPlayerSessionId) =>
        state.SolvedTitlePlayers.ContainsKey(normalizedPlayerSessionId) &&
        state.SolvedArtistPlayers.ContainsKey(normalizedPlayerSessionId);

    public static bool HasPlayerReachedMaxGuesses(this RoomRuntimeState state, string normalizedPlayerSessionId) =>
        state.Options.Matching.MaxGuessesPerSong is int max &&
        max > 0 &&
        state.GuessAttemptsBySessionId.GetValueOrDefault(normalizedPlayerSessionId, 0) >= max;

    public static bool HasPlayerPassed(this RoomRuntimeState state, string normalizedPlayerSessionId) =>
        state.PassedSessionIds.Contains(normalizedPlayerSessionId);

    public static bool IsPlayerDoneWithCurrentSong(this RoomRuntimeState state, string normalizedPlayerSessionId)
    {
        if (state.HasPlayerReachedMaxGuesses(normalizedPlayerSessionId) ||
            state.HasPlayerPassed(normalizedPlayerSessionId))
        {
            return true;
        }

        bool solvedTitle = state.SolvedTitlePlayers.ContainsKey(normalizedPlayerSessionId);
        bool solvedArtist = state.SolvedArtistPlayers.ContainsKey(normalizedPlayerSessionId);
        return state.Options.Matching.RequiredTargets switch
        {
            RequiredTargets.TitleOnly => solvedTitle,
            RequiredTargets.ArtistOnly => solvedArtist,
            RequiredTargets.TitleOrArtist => solvedTitle || solvedArtist,
            _ => solvedTitle && solvedArtist
        };
    }

    public static int GetRemainingWrongGuessCooldownMs(
        this RoomRuntimeState state,
        string normalizedPlayerSessionId,
        DateTimeOffset nowUtc)
    {
        int configuredCooldownMs = Math.Max(0, state.Options.Matching.WrongGuessCooldownMs);
        if (configuredCooldownMs == 0 ||
            !state.WrongGuessLastAttemptUtc.TryGetValue(normalizedPlayerSessionId, out DateTimeOffset lastAttemptUtc))
        {
            return 0;
        }

        double elapsedMs = (nowUtc - lastAttemptUtc).TotalMilliseconds;
        int remainingMs = configuredCooldownMs - (int)Math.Floor(elapsedMs);
        return remainingMs > 0 ? remainingMs : 0;
    }

    public static int ActiveConnectedPlayerCount(this RoomRuntimeState state)
    {
        int count = 0;
        foreach (RoomPlayerState player in state.PlayersBySessionId.Values)
        {
            if (player.IsConnected)
            {
                count++;
            }
        }

        return count;
    }

    public static bool HaveAllActivePlayersSolved(this RoomRuntimeState state)
    {
        int activeCount = 0;
        foreach (RoomPlayerState player in state.PlayersBySessionId.Values)
        {
            if (!player.IsConnected)
            {
                continue;
            }

            activeCount++;
            if (!state.IsPlayerDoneWithCurrentSong(player.PlayerSessionId))
            {
                return false;
            }
        }

        return activeCount > 0;
    }

    public static bool ShouldEndSongEarly(this RoomRuntimeState state)
    {
        EndSongEarlyMode mode = state.Options.Pacing.EndSongEarlyMode;
        if (mode == EndSongEarlyMode.Off)
        {
            return false;
        }

        if (mode == EndSongEarlyMode.AllSolved)
        {
            return state.HaveAllActivePlayersSolved();
        }

        int activeCount = 0;
        int doneCount = 0;
        foreach (RoomPlayerState player in state.PlayersBySessionId.Values)
        {
            if (!player.IsConnected)
            {
                continue;
            }

            activeCount++;
            if (state.IsPlayerDoneWithCurrentSong(player.PlayerSessionId))
            {
                doneCount++;
            }
        }

        if (activeCount == 0)
        {
            return false;
        }

        int threshold = Math.Max(1, state.Options.Pacing.EndSongEarlyThreshold);
        return mode switch
        {
            EndSongEarlyMode.PercentSolved => doneCount * 100 >= activeCount * Math.Clamp(threshold, 1, 100),
            EndSongEarlyMode.FirstNSolvers => doneCount >= threshold,
            _ => false
        };
    }
}
