using Musically.API.Contracts;
using Musically.API.Game.Engine;

namespace Musically.API.Game;

/// <summary>
/// [Layer 0] Leaderboard, roster-page, and scoreboard projection helpers mapping in-memory
/// <see cref="RoomRuntimeState"/> into client summary DTOs without inflating <see cref="RoomRuntimeState"/> itself.
/// Supports unified 1-entity team+solo rankings in <see cref="CompetitionFormat.Teams"/> mode, keeping
/// nested <see cref="PlayerSummaryDto.TeamMembers"/> off SignalR push previews (&lt; 4 KB).
/// </summary>
[EngineLayer(EngineTier.Kernel, "Room leaderboard, roster page, and scoreboard projection helpers")]
public static class RoomLeaderboardProjections
{
    public static IReadOnlyList<PlayerSummaryDto> BuildTopLeaderboard(
        this RoomRuntimeState state,
        int maxEntries = 15)
    {
        if (IsTeamsMode(state))
        {
            return state.BuildFullGameLeaderboard(Math.Max(0, state.CurrentGameRoundNumber), includeTeamMembers: false)
                .Take(maxEntries)
                .ToArray();
        }

        return state.PlayersBySessionId.Values
            .OrderByDescending(p => p.TotalScore)
            .ThenBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.LastSeenUtc)
            .Take(maxEntries)
            .Select(p => p.ToSummaryDto())
            .ToArray();
    }

    public static RoomPlayersPageDto BuildConnectedPlayersPage(
        this RoomRuntimeState state,
        int page,
        int pageSize)
    {
        if (IsTeamsMode(state))
        {
            List<PlayerSummaryDto> entities = [];
            foreach (RoomTeamState team in state.TeamsById.Values
                         .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
                         .ThenBy(t => t.CreatedAtUtc))
            {
                PlayerSummaryDto[] connectedMembers = state.PlayersBySessionId.Values
                    .Where(p => p.IsConnected && p.TeamId == team.TeamId)
                    .OrderBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(p => p.PublicPlayerId)
                    .Select(p => p.ToSummaryDto())
                    .ToArray();
                if (connectedMembers.Length == 0)
                {
                    continue;
                }

                entities.Add(new PlayerSummaryDto(
                    team.TeamId,
                    team.Name,
                    TeamScoringHelper.ComputeTeamGameTotal(state, team.TeamId, state.CurrentGameRoundNumber),
                    LastSongPoints: null,
                    IsRegistered: false,
                    IsTeam: true,
                    TeamCode: team.TeamCode,
                    TeamMembers: connectedMembers));
            }

            foreach (RoomPlayerState solo in state.PlayersBySessionId.Values
                         .Where(p => p.IsConnected && !p.TeamId.HasValue)
                         .OrderBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase)
                         .ThenBy(p => p.PublicPlayerId))
            {
                entities.Add(solo.ToSummaryDto());
            }

            return BuildPageFromSortedRoster(state.RoomCode, entities, page, pageSize);
        }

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

    public static IReadOnlyList<PlayerSummaryDto> BuildFullSongLeaderboard(
        this RoomRuntimeState state,
        bool includeTeamMembers = true)
    {
        if (IsTeamsMode(state))
        {
            return BuildTeamEntitySongLeaderboard(state, includeTeamMembers);
        }

        return state.PlayersBySessionId.Values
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
    }

    public static IReadOnlyList<PlayerSummaryDto> BuildFullRoundLeaderboard(
        this RoomRuntimeState state,
        int gameRoundNumber,
        bool includeTeamMembers = true)
    {
        if (IsTeamsMode(state))
        {
            return BuildTeamEntityRoundLeaderboard(state, gameRoundNumber, includeTeamMembers);
        }

        return state.PlayersBySessionId.Values
            .Select(p =>
            {
                int roundScore = GetPlayerRoundScore(state, p, gameRoundNumber) +
                                 p.ThemeBonusByRound.GetValueOrDefault(gameRoundNumber, 0);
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
    }

    public static IReadOnlyList<PlayerSummaryDto> BuildFullGameLeaderboard(
        this RoomRuntimeState state,
        int activeRoundNumber,
        bool includeTeamMembers = true)
    {
        if (IsTeamsMode(state))
        {
            return BuildTeamEntityGameLeaderboard(state, activeRoundNumber, includeTeamMembers);
        }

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
        bool hidePlaylistNames = state.Options.Theme?.HidePlaylistNames ?? true;
        string? playlistName = hidePlaylistNames ? null : state.GetRoundPlan(activeRound)?.PlaylistName;

        string primaryTitle;
        string secondaryTitle;
        IReadOnlyList<PlayerSummaryDto> primaryFull;
        IReadOnlyList<PlayerSummaryDto> secondaryFull;

        if (kind == SummaryKind.Song)
        {
            primaryTitle = $"Song {Math.Max(1, state.CurrentSongNumber)} Results";
            secondaryTitle = $"Round {activeRound} Standings (Song {Math.Max(1, state.CurrentSongNumber)}/{effectiveSongs})";
            primaryFull = state.BuildFullSongLeaderboard(includeTeamMembers: true);
            secondaryFull = state.BuildFullRoundLeaderboard(activeRound, includeTeamMembers: true);
        }
        else if (kind == SummaryKind.Round)
        {
            primaryTitle = $"Song {Math.Max(1, state.CurrentSongNumber)} Results";
            secondaryTitle = $"Round {activeRound} Final Results";
            primaryFull = state.BuildFullSongLeaderboard(includeTeamMembers: true);
            secondaryFull = state.BuildFullRoundLeaderboard(activeRound, includeTeamMembers: true);
        }
        else
        {
            primaryTitle = state.CurrentGameRoundNumber > 0
                ? $"Final Round Results (Round {activeRound})"
                : "Final Round Results";
            secondaryTitle = "Final Overall Game Standings";
            primaryFull = state.CurrentGameRoundNumber > 0
                ? state.BuildFullRoundLeaderboard(activeRound, includeTeamMembers: true)
                : state.BuildFullGameLeaderboard(0, includeTeamMembers: true);
            secondaryFull = state.BuildFullGameLeaderboard(activeRound, includeTeamMembers: true);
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
            secondaryFull.Count,
            StripMembersForPreview(primaryFull),
            StripMembersForPreview(secondaryFull));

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
        if (IsTeamsMode(state))
        {
            return TeamScoringHelper.ComputeMaxEntityRoundScore(state, gameRoundNumber);
        }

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

    private static bool IsTeamsMode(RoomRuntimeState state) =>
        state.MatchSettings.CompetitionFormat == CompetitionFormat.Teams;

    private static PlayerSummaryDto[] StripMembersForPreview(IReadOnlyList<PlayerSummaryDto> full) =>
        full.Take(RoomDomainRules.MaxSummaryPreviewEntries)
            .Select(p => p.TeamMembers is null ? p : p with { TeamMembers = null })
            .ToArray();

    private static IReadOnlyList<PlayerSummaryDto> BuildTeamEntitySongLeaderboard(
        RoomRuntimeState state,
        bool includeTeamMembers)
    {
        int roundNum = Math.Max(1, state.CurrentGameRoundNumber);
        int songNum = Math.Max(1, state.CurrentSongNumber);
        List<(PlayerSummaryDto Dto, int TieTotal, DateTimeOffset CreatedAt)> rows = [];

        foreach (RoomTeamState team in state.TeamsById.Values)
        {
            int songScore = TeamScoringHelper.ComputeTeamSongScore(state, team.TeamId, roundNum, songNum);
            int gameTotal = TeamScoringHelper.ComputeTeamGameTotal(state, team.TeamId, state.CurrentGameRoundNumber);
            PlayerSummaryDto[]? members = includeTeamMembers
                ? BuildTeamMemberDtos(state, team.TeamId, m => m.CurrentSongScore, m => m.CurrentSongScore > 0 ? m.CurrentSongScore : null)
                : null;
            rows.Add((
                new PlayerSummaryDto(team.TeamId, team.Name, songScore, songScore > 0 ? songScore : null, false, IsTeam: true, TeamCode: team.TeamCode, TeamMembers: members),
                gameTotal,
                team.CreatedAtUtc));
        }

        foreach (RoomPlayerState solo in state.PlayersBySessionId.Values.Where(p => !p.TeamId.HasValue))
        {
            rows.Add((
                new PlayerSummaryDto(solo.PublicPlayerId, solo.DisplayName, solo.CurrentSongScore, solo.CurrentSongScore > 0 ? solo.CurrentSongScore : null, solo.IsRegistered),
                solo.TotalScore,
                solo.LastSeenUtc));
        }

        return rows
            .OrderByDescending(r => r.Dto.TotalScore)
            .ThenByDescending(r => r.TieTotal)
            .ThenBy(r => r.Dto.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.CreatedAt)
            .Select(r => r.Dto)
            .ToArray();
    }

    private static IReadOnlyList<PlayerSummaryDto> BuildTeamEntityRoundLeaderboard(
        RoomRuntimeState state,
        int gameRoundNumber,
        bool includeTeamMembers)
    {
        int songNum = Math.Max(1, state.CurrentSongNumber);
        List<(PlayerSummaryDto Dto, int TieTotal, DateTimeOffset CreatedAt)> rows = [];

        foreach (RoomTeamState team in state.TeamsById.Values)
        {
            int roundScore = TeamScoringHelper.ComputeTeamRoundTotal(state, team.TeamId, gameRoundNumber);
            int songDelta = TeamScoringHelper.ComputeTeamSongScore(state, team.TeamId, gameRoundNumber, songNum);
            int gameTotal = TeamScoringHelper.ComputeTeamGameTotal(state, team.TeamId, state.CurrentGameRoundNumber);
            PlayerSummaryDto[]? members = includeTeamMembers
                ? BuildTeamMemberDtos(
                    state,
                    team.TeamId,
                    m => GetPlayerRoundScore(state, m, gameRoundNumber),
                    m => m.CurrentSongScore > 0 ? m.CurrentSongScore : null)
                : null;
            rows.Add((
                new PlayerSummaryDto(team.TeamId, team.Name, roundScore, songDelta > 0 ? songDelta : null, false, IsTeam: true, TeamCode: team.TeamCode, TeamMembers: members),
                gameTotal,
                team.CreatedAtUtc));
        }

        foreach (RoomPlayerState solo in state.PlayersBySessionId.Values.Where(p => !p.TeamId.HasValue))
        {
            int roundScore = GetPlayerRoundScore(state, solo, gameRoundNumber);
            rows.Add((
                new PlayerSummaryDto(solo.PublicPlayerId, solo.DisplayName, roundScore, solo.CurrentSongScore > 0 ? solo.CurrentSongScore : null, solo.IsRegistered),
                solo.TotalScore,
                solo.LastSeenUtc));
        }

        return rows
            .OrderByDescending(r => r.Dto.TotalScore)
            .ThenByDescending(r => r.TieTotal)
            .ThenBy(r => r.Dto.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.CreatedAt)
            .Select(r => r.Dto)
            .ToArray();
    }

    private static IReadOnlyList<PlayerSummaryDto> BuildTeamEntityGameLeaderboard(
        RoomRuntimeState state,
        int activeRoundNumber,
        bool includeTeamMembers)
    {
        int maxEntityRound = state.ScoringMode == ScoringMode.Relative && activeRoundNumber > 0
            ? TeamScoringHelper.ComputeMaxEntityRoundScore(state, activeRoundNumber)
            : 0;
        List<(PlayerSummaryDto Dto, int TieRound, DateTimeOffset CreatedAt)> rows = [];

        foreach (RoomTeamState team in state.TeamsById.Values)
        {
            int gameTotal = TeamScoringHelper.ComputeTeamGameTotal(state, team.TeamId, activeRoundNumber);
            int roundPts = activeRoundNumber > 0 ? TeamScoringHelper.ComputeTeamRoundTotal(state, team.TeamId, activeRoundNumber) : 0;
            int contrib = state.ScoringMode == ScoringMode.Relative && activeRoundNumber > 0
                ? ScoreCalculator.CalculateRelativeGameScore(roundPts, maxEntityRound, state.Options.Scoring.RelativeRoundTargetPoints)
                : roundPts;
            PlayerSummaryDto[]? members = includeTeamMembers
                ? BuildTeamMemberDtos(state, team.TeamId, m => m.TotalScore, m => m.LastSongPoints)
                : null;
            rows.Add((
                new PlayerSummaryDto(team.TeamId, team.Name, gameTotal, contrib > 0 ? contrib : null, false, IsTeam: true, TeamCode: team.TeamCode, TeamMembers: members),
                roundPts,
                team.CreatedAtUtc));
        }

        foreach (RoomPlayerState solo in state.PlayersBySessionId.Values.Where(p => !p.TeamId.HasValue))
        {
            int roundPts = activeRoundNumber > 0 ? GetPlayerRoundScore(state, solo, activeRoundNumber) : 0;
            int contrib = state.ScoringMode == ScoringMode.Relative && activeRoundNumber > 0
                ? ScoreCalculator.CalculateRelativeGameScore(roundPts, maxEntityRound, state.Options.Scoring.RelativeRoundTargetPoints)
                : roundPts;
            rows.Add((
                new PlayerSummaryDto(solo.PublicPlayerId, solo.DisplayName, solo.TotalScore, contrib > 0 ? contrib : null, solo.IsRegistered),
                solo.CurrentRoundScore,
                solo.LastSeenUtc));
        }

        return rows
            .OrderByDescending(r => r.Dto.TotalScore)
            .ThenByDescending(r => r.TieRound)
            .ThenBy(r => r.Dto.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.CreatedAt)
            .Select(r => r.Dto)
            .ToArray();
    }

    private static PlayerSummaryDto[] BuildTeamMemberDtos(
        RoomRuntimeState state,
        Guid teamId,
        Func<RoomPlayerState, int> scoreSelector,
        Func<RoomPlayerState, int?> deltaSelector) =>
        state.PlayersBySessionId.Values
            .Where(p => p.TeamId == teamId)
            .OrderByDescending(scoreSelector)
            .ThenBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.PublicPlayerId)
            .Select(p => new PlayerSummaryDto(
                p.PublicPlayerId,
                p.DisplayName,
                scoreSelector(p),
                deltaSelector(p),
                p.IsRegistered))
            .ToArray();
}
