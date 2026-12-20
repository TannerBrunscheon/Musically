using Musically.API.Contracts;
using Musically.API.Game.Engine;

namespace Musically.API.Game;

/// <summary>
/// [Layer 0] Leaderboard, roster-page, and scoreboard projection helpers mapping in-memory
/// <see cref="RoomRuntimeState"/> into client summary DTOs without inflating <see cref="RoomRuntimeState"/> itself.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Room leaderboard, roster page, and scoreboard projection helpers")]
public static class RoomLeaderboardProjections
{
    public static IReadOnlyList<PlayerSummaryDto> BuildTopLeaderboard(
        this RoomRuntimeState state,
        int maxEntries = 15) =>
        state.PlayersBySessionId.Values
            .OrderByDescending(p => p.TotalScore)
            .ThenBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.LastSeenUtc)
            .Take(maxEntries)
            .Select(p => p.ToSummaryDto())
            .ToArray();

    public static RoomPlayersPageDto BuildConnectedPlayersPage(
        this RoomRuntimeState state,
        int page,
        int pageSize)
    {
        IReadOnlyList<PlayerSummaryDto> ordered = state.PlayersBySessionId.Values
            .Where(p => p.IsConnected)
            .OrderByDescending(p => p.TotalScore)
            .ThenBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.LastSeenUtc)
            .ThenBy(p => p.PublicPlayerId)
            .Select(p => p.ToSummaryDto())
            .ToArray();

        return BuildPageFromSortedRoster(state.RoomCode, ordered, page, pageSize);
    }

    public static RoomPlayersPageDto BuildPageFromSortedRoster(
        string roomCode,
        IReadOnlyList<PlayerSummaryDto> sortedAllPlayers,
        int page,
        int pageSize)
    {
        int clampedPageSize = Math.Clamp(pageSize, 1, 50);
        int totalCount = sortedAllPlayers.Count;
        int totalPages = Math.Max(1, (int)Math.Ceiling(totalCount / (double)clampedPageSize));
        int clampedPage = Math.Clamp(page, 1, totalPages);
        int skip = (clampedPage - 1) * clampedPageSize;

        IReadOnlyList<PlayerSummaryDto> pageSlice = sortedAllPlayers
            .Skip(skip)
            .Take(clampedPageSize)
            .ToArray();

        return new RoomPlayersPageDto(roomCode, totalCount, clampedPage, clampedPageSize, totalPages, pageSlice);
    }

    public static IReadOnlyList<PlayerSummaryDto> BuildFullSongLeaderboard(this RoomRuntimeState state) =>
        state.PlayersBySessionId.Values
            .OrderByDescending(p => p.CurrentSongScore)
            .ThenByDescending(p => p.TotalScore)
            .ThenBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.LastSeenUtc)
            .Select(p => new PlayerSummaryDto(
                p.PublicPlayerId,
                p.DisplayName,
                p.CurrentSongScore,
                p.CurrentSongScore > 0 ? p.CurrentSongScore : null,
                p.IsRegistered))
            .ToArray();

    public static IReadOnlyList<PlayerSummaryDto> BuildFullRoundLeaderboard(
        this RoomRuntimeState state,
        int gameRoundNumber) =>
        state.PlayersBySessionId.Values
            .Select(p =>
            {
                int roundScore = GetPlayerRoundScore(state, p, gameRoundNumber);
                int? delta = p.CurrentSongScore > 0 ? p.CurrentSongScore : null;
                return (Player: p, RoundScore: roundScore, Delta: delta);
            })
            .OrderByDescending(x => x.RoundScore)
            .ThenByDescending(x => x.Player.TotalScore)
            .ThenBy(x => x.Player.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.Player.LastSeenUtc)
            .Select(x => new PlayerSummaryDto(
                x.Player.PublicPlayerId,
                x.Player.DisplayName,
                x.RoundScore,
                x.Delta,
                x.Player.IsRegistered))
            .ToArray();

    public static IReadOnlyList<PlayerSummaryDto> BuildFullGameLeaderboard(
        this RoomRuntimeState state,
        int activeRoundNumber)
    {
        int maxRound = state.ScoringMode == ScoringMode.Relative && activeRoundNumber > 0
            ? ComputeMaxRoundScore(state, activeRoundNumber)
            : 0;

        return state.PlayersBySessionId.Values
            .Select(p =>
            {
                int roundPts = activeRoundNumber > 0 ? GetPlayerRoundScore(state, p, activeRoundNumber) : 0;
                int gameContrib = state.ScoringMode == ScoringMode.Relative && activeRoundNumber > 0
                    ? ScoreCalculator.CalculateRelativeGameScore(roundPts, maxRound, state.Options.Scoring.RelativeRoundTargetPoints)
                    : roundPts;

                return (Player: p, GameContrib: gameContrib);
            })
            .OrderByDescending(x => x.Player.TotalScore)
            .ThenByDescending(x => x.Player.CurrentRoundScore)
            .ThenBy(x => x.Player.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.Player.LastSeenUtc)
            .Select(x => new PlayerSummaryDto(
                x.Player.PublicPlayerId,
                x.Player.DisplayName,
                x.Player.TotalScore,
                x.GameContrib > 0 ? x.GameContrib : null,
                x.Player.IsRegistered))
            .ToArray();
    }

    public static (SummaryDetailsDto Preview, RoomScoreboardsDto Full) BuildDualScoreboards(
        this RoomRuntimeState state,
        SummaryKind kind,
        RoomStatus targetStatus,
        RoomRoundConfig? song)
    {
        int activeRound = Math.Max(1, state.CurrentGameRoundNumber);
        int effectiveSongs = state.GetEffectiveSongsInRound(activeRound);
        string? playlistName = state.GetRoundPlan(activeRound)?.PlaylistName;

        string primaryTitle;
        string secondaryTitle;
        IReadOnlyList<PlayerSummaryDto> primaryFull;
        IReadOnlyList<PlayerSummaryDto> secondaryFull;

        if (kind == SummaryKind.Song)
        {
            primaryTitle = $"Song {Math.Max(1, state.CurrentSongNumber)} Results";
            secondaryTitle = $"Round {activeRound} Standings (Song {Math.Max(1, state.CurrentSongNumber)}/{effectiveSongs})";
            primaryFull = state.BuildFullSongLeaderboard();
            secondaryFull = state.BuildFullRoundLeaderboard(activeRound);
        }
        else if (kind == SummaryKind.Round)
        {
            primaryTitle = $"Round {activeRound} Final Results";
            secondaryTitle = $"Overall Game Standings (Round {activeRound}/{state.TotalRounds})";
            primaryFull = state.BuildFullRoundLeaderboard(activeRound);
            secondaryFull = state.BuildFullGameLeaderboard(activeRound);
        }
        else
        {
            primaryTitle = state.CurrentGameRoundNumber > 0
                ? $"Final Round Results (Round {activeRound})"
                : "Final Round Results";
            secondaryTitle = "Final Overall Game Standings";
            primaryFull = state.CurrentGameRoundNumber > 0
                ? state.BuildFullRoundLeaderboard(activeRound)
                : state.BuildFullGameLeaderboard(0);
            secondaryFull = state.BuildFullGameLeaderboard(activeRound);
        }

        SummaryDetailsDto preview = new(
            song?.RoundId ?? Guid.Empty,
            kind,
            targetStatus,
            state.CurrentGameRoundNumber,
            state.TotalRounds,
            state.CurrentSongNumber,
            effectiveSongs,
            playlistName,
            state.ScoringMode,
            song?.CleanTitle ?? "Game Complete",
            song?.ArtistName ?? string.Empty,
            song?.AlbumArtUrl,
            primaryTitle,
            secondaryTitle,
            state.PlayersBySessionId.Count,
            primaryFull.Take(RoomDomainRules.MaxSummaryPreviewEntries).ToArray(),
            secondaryFull.Take(RoomDomainRules.MaxSummaryPreviewEntries).ToArray());

        RoomScoreboardsDto full = new(
            state.RoomCode,
            kind,
            state.CurrentGameRoundNumber,
            state.TotalRounds,
            state.CurrentSongNumber,
            effectiveSongs,
            state.ScoringMode,
            primaryTitle,
            secondaryTitle,
            primaryFull,
            secondaryFull);

        return (preview, full);
    }

    internal static int GetPlayerRoundScore(RoomRuntimeState state, RoomPlayerState player, int gameRoundNumber) =>
        gameRoundNumber == state.CurrentGameRoundNumber
            ? player.CurrentRoundScore
            : player.RoundScoresByRound.GetValueOrDefault(gameRoundNumber, 0);

    internal static int ComputeMaxRoundScore(RoomRuntimeState state, int gameRoundNumber)
    {
        int maxRound = 0;
        foreach (RoomPlayerState player in state.PlayersBySessionId.Values)
        {
            int roundScore = GetPlayerRoundScore(state, player, gameRoundNumber);
            if (roundScore > maxRound)
            {
                maxRound = roundScore;
            }
        }

        return maxRound;
    }
}
