using Musically.API.Contracts;
using Musically.API.Game.Engine;

namespace Musically.API.Game;

/// <summary>
/// [Layer 0] Read/projection helpers mapping in-memory <see cref="RoomRuntimeState"/> into client DTOs and
/// persistence score snapshots without inflating <see cref="RoomRuntimeState"/> itself.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Room state DTO and snapshot projection helpers")]
public static class RoomStateProjections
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
                    ? ScoreCalculator.CalculateRelativeGameScore(roundPts, maxRound)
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

    public static RoomOptionsDto BuildRoomOptionsDto(this RoomRuntimeState state) =>
        new(
            state.ScoringMode,
            state.EndSongEarlyEnabled,
            state.AutoAdvanceEnabled,
            state.SummaryDurationMs,
            state.ScoreboardRevealIntervalMs);

    public static RoomSyncSnapshotDto BuildSyncSnapshot(
        this RoomRuntimeState state,
        string? callerPlayerSessionId,
        bool includeHostPlayback,
        DateTimeOffset? nowUtc = null,
        IReadOnlyList<PlayerSummaryDto>? fallbackTopPlayers = null)
    {
        RoomRoundConfig? round = state.CurrentRound;
        DateTimeOffset effectiveNow = nowUtc ?? DateTimeOffset.UtcNow;
        int elapsedMs = round is null ? 0 : state.ComputeEffectiveElapsedMs(effectiveNow);
        if (round is not null && state.Status is RoomStatus.SongSummary or RoomStatus.RoundSummary or RoomStatus.Finished)
        {
            elapsedMs = round.DurationMs;
        }

        bool hasSolvedTitle = false;
        bool hasSolvedArtist = false;
        int callerTotalScore = 0;
        int callerRoundScore = 0;
        int callerSongScore = 0;
        if (!string.IsNullOrEmpty(callerPlayerSessionId))
        {
            hasSolvedTitle = state.SolvedTitlePlayers.ContainsKey(callerPlayerSessionId);
            hasSolvedArtist = state.SolvedArtistPlayers.ContainsKey(callerPlayerSessionId);
            if (state.PlayersBySessionId.TryGetValue(callerPlayerSessionId, out RoomPlayerState? callerState))
            {
                callerTotalScore = callerState.TotalScore;
                callerRoundScore = callerState.CurrentRoundScore;
                callerSongScore = callerState.CurrentSongScore;
            }
        }

        IReadOnlyList<PlayerSummaryDto> topPlayers = state.PlayersBySessionId.Count > 0 || fallbackTopPlayers is null
            ? state.BuildTopLeaderboard()
            : fallbackTopPlayers;

        int activeRound = Math.Max(0, state.CurrentGameRoundNumber);
        RoomRoundPlanState? activePlan = activeRound > 0 ? state.GetRoundPlan(activeRound) : null;
        int effectiveSongsInRound = activePlan?.EffectiveSongsCount ?? state.SongsPerRound;
        RoomRoundPlanDto[]? roundPlanDtos = state.RoundPlans.Count > 0
            ? state.RoundPlans.OrderBy(p => p.GameRoundNumber).Select(p => p.ToDto()).ToArray()
            : null;

        SummaryDetailsDto? summaryDetails = state.LastSummaryDetails;
        if (summaryDetails is null && state.Status is RoomStatus.SongSummary or RoomStatus.RoundSummary or RoomStatus.Finished)
        {
            SummaryKind fallbackKind = state.Status switch
            {
                RoomStatus.SongSummary => SummaryKind.Song,
                RoomStatus.RoundSummary => SummaryKind.Round,
                _ => SummaryKind.Game
            };
            (summaryDetails, _) = state.BuildDualScoreboards(fallbackKind, state.Status, round);
        }

        return new RoomSyncSnapshotDto(
            state.RoomCode,
            state.Status,
            state.CurrentRoundNumber,
            state.TotalRounds,
            round?.RoundId,
            state.GetCurrentTitleMask(),
            state.GetCurrentArtistMask(),
            elapsedMs,
            round?.DurationMs ?? 0,
            hasSolvedTitle,
            hasSolvedArtist,
            callerTotalScore,
            includeHostPlayback ? round?.ProviderType : null,
            includeHostPlayback ? round?.PlaybackUri : null,
            includeHostPlayback ? round?.StartOffsetMs : null,
            includeHostPlayback && round is not null ? state.LastKnownAudioOffsetMs : null,
            topPlayers,
            state.CurrentGameRoundNumber,
            state.SongsPerRound,
            state.CurrentSongNumber,
            effectiveSongsInRound,
            activePlan?.PlaylistName,
            state.ScoringMode,
            callerRoundScore,
            callerSongScore,
            roundPlanDtos,
            summaryDetails,
            includeHostPlayback ? state.BuildHostActiveSong() : null,
            state.ScoreboardRevealCompleted,
            state.BuildRoomOptionsDto());
    }

    public static IReadOnlyList<PlayerScoreSnapshotRecord> FinalizeRoundScores(
        this RoomRuntimeState state,
        int gameRoundNumber,
        bool markCompleted)
    {
        if (markCompleted)
        {
            RoomRoundPlanState? plan = state.GetRoundPlan(gameRoundNumber);
            if (plan is not null)
            {
                plan.IsCompleted = true;
            }
        }

        foreach (RoomPlayerState player in state.PlayersBySessionId.Values)
        {
            player.RoundScoresByRound[gameRoundNumber] = player.CurrentRoundScore;
        }

        state.RecomputeAllGameScores();
        return state.BuildPlayerScoreSnapshots(gameRoundNumber);
    }

    public static IReadOnlyList<PlayerScoreSnapshotRecord> BuildPlayerScoreSnapshots(
        this RoomRuntimeState state,
        int gameRoundNumber)
    {
        if (state.PlayersBySessionId.Count == 0)
        {
            return [];
        }

        int maxRoundScore = state.ScoringMode == ScoringMode.Relative
            ? ComputeMaxRoundScore(state, gameRoundNumber)
            : 0;

        List<PlayerScoreSnapshotRecord> snapshots = new(state.PlayersBySessionId.Count);
        foreach (RoomPlayerState player in state.PlayersBySessionId.Values)
        {
            int roundScore = GetPlayerRoundScore(state, player, gameRoundNumber);
            int gamePointsAwarded = state.ScoringMode == ScoringMode.Relative
                ? ScoreCalculator.CalculateRelativeGameScore(roundScore, maxRoundScore)
                : roundScore;
            snapshots.Add(new PlayerScoreSnapshotRecord(
                player.PlayerSessionId,
                player.CurrentSongScore,
                roundScore,
                player.CurrentSongScore,
                player.TotalScore,
                gamePointsAwarded));
        }

        return snapshots;
    }

    private static int GetPlayerRoundScore(RoomRuntimeState state, RoomPlayerState player, int gameRoundNumber) =>
        gameRoundNumber == state.CurrentGameRoundNumber
            ? player.CurrentRoundScore
            : player.RoundScoresByRound.GetValueOrDefault(gameRoundNumber, 0);

    private static int ComputeMaxRoundScore(RoomRuntimeState state, int gameRoundNumber)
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

    public static RoomQueueDto BuildRoomQueue(this RoomRuntimeState state)
    {
        List<RoundQueueGroupDto> rounds = new(state.RoundPlans.Count);
        foreach (RoomRoundPlanState plan in state.RoundPlans.OrderBy(p => p.GameRoundNumber))
        {
            bool isStarted = state.CurrentGameRoundNumber > 0 &&
                (plan.GameRoundNumber <= state.CurrentGameRoundNumber || plan.PlayedSongsCount > 0 || plan.IsCompleted);
            bool isCompleted = plan.IsCompleted ||
                state.IsFinished ||
                (state.CurrentGameRoundNumber > 0 && plan.GameRoundNumber < state.CurrentGameRoundNumber) ||
                (plan.GameRoundNumber == state.CurrentGameRoundNumber && state.Status == RoomStatus.RoundSummary);

            List<QueuedSongSlotDto> slots = new(plan.QueuedTrackIds.Count);
            for (int idx = 0; idx < plan.QueuedTrackIds.Count; idx++)
            {
                int songNum = idx + 1;
                Guid trackId = plan.QueuedTrackIds[idx];
                state.TrackMetadataById.TryGetValue(trackId, out SelectedTrack? meta);

                string slotStatus = ResolveQueueSlotStatus(state, plan, isCompleted, songNum);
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

    private static string ResolveQueueSlotStatus(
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
            return state.IsActiveSongPhase
                ? "playing"
                : "played";
        }

        return "upcoming";
    }

    public static HostActiveSongDto? BuildHostActiveSong(this RoomRuntimeState state)
    {
        if (state.CurrentRound is null)
        {
            return null;
        }

        int activeGameRound = Math.Max(1, state.CurrentRound.GameRoundNumber);
        return new HostActiveSongDto(
            state.CurrentRound.RoundId,
            state.CurrentRound.CleanTitle,
            state.CurrentRound.RawTitle,
            state.CurrentRound.ArtistName,
            state.CurrentRound.AlbumArtUrl,
            state.CurrentRound.ProviderType,
            activeGameRound,
            Math.Max(1, state.CurrentRound.SongNumber),
            state.GetEffectiveSongsInRound(activeGameRound));
    }
}
