using Musically.API.Contracts;
using Musically.API.Game.Engine;

namespace Musically.API.Game;

/// <summary>
/// [Layer 0] Sync-snapshot, room-queue, host-active-song, and persistence score-snapshot projection helpers
/// mapping in-memory <see cref="RoomRuntimeState"/> into client/persistence DTOs without inflating
/// <see cref="RoomRuntimeState"/> itself.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Room sync snapshot, queue, and persistence projection helpers")]
public static class RoomSyncProjections
{
    public static RoomOptionsDto BuildRoomOptionsDto(this RoomRuntimeState state) =>
        state.Options;

    public static RoomSyncSnapshotDto BuildSyncSnapshot(
        this RoomRuntimeState state,
        string? callerPlayerSessionId,
        bool includeHostPlayback,
        DateTimeOffset? nowUtc = null)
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
        Guid? callerTeamId = null;
        if (!string.IsNullOrEmpty(callerPlayerSessionId))
        {
            hasSolvedTitle = state.SolvedTitlePlayers.ContainsKey(callerPlayerSessionId);
            hasSolvedArtist = state.SolvedArtistPlayers.ContainsKey(callerPlayerSessionId);
            if (state.PlayersBySessionId.TryGetValue(callerPlayerSessionId, out RoomPlayerState? callerState))
            {
                callerTotalScore = callerState.TotalScore;
                callerRoundScore = callerState.CurrentRoundScore;
                callerSongScore = callerState.CurrentSongScore;
                callerTeamId = callerState.TeamId;
            }
        }

        IReadOnlyList<PlayerSummaryDto> topPlayers = state.BuildTopLeaderboard();

        int activeRound = Math.Max(0, state.CurrentGameRoundNumber);
        RoomRoundPlanState? activePlan = activeRound > 0 ? state.GetRoundPlan(activeRound) : null;
        int effectiveSongsInRound = activePlan?.EffectiveSongsCount ?? state.SongsPerRound;
        bool hidePlaylistNames = !includeHostPlayback && (state.Options.Theme?.HidePlaylistNames ?? true);
        RoomRoundPlanDto[]? roundPlanDtos = state.RoundPlans.Count > 0
            ? state.RoundPlans
                .OrderBy(p => p.GameRoundNumber)
                .Select(p =>
                {
                    RoomRoundPlanDto dto = p.ToDto();
                    return hidePlaylistNames
                        ? dto with { PlaylistName = null, SecretThemeAnswer = null }
                        : dto;
                })
                .ToArray()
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
            hidePlaylistNames ? null : activePlan?.PlaylistName,
            state.ScoringMode,
            callerRoundScore,
            callerSongScore,
            roundPlanDtos,
            summaryDetails,
            includeHostPlayback ? state.BuildHostActiveSong() : null,
            state.ScoreboardRevealCompleted,
            state.BuildRoomOptionsDto(),
            state.RevealedStepIndex,
            state.TotalRevealSteps,
            state.ShowJoinQrOverlay,
            state.DisplayConnectionIds.Count,
            includeHostPlayback ? state.BuildHostUpNextSong() : null,
            state.Raffles.BuildPublicDraw(),
            includeHostPlayback ? null : state.Raffles.BuildCallerTickets(callerPlayerSessionId),
            state.MatchSettings,
            BuildTeamDtosForSnapshot(state),
            callerTeamId,
            state.Theme.BuildRoundThemeStateDto(state, state.CurrentGameRoundNumber, callerPlayerSessionId),
            state.LeagueId,
            state.LeagueName,
            state.CountsTowardStandings);
    }

    private static IReadOnlyList<RoomTeamDto>? BuildTeamDtosForSnapshot(RoomRuntimeState state)
    {
        if (state.MatchSettings.CompetitionFormat != CompetitionFormat.Teams || state.TeamsById.Count == 0)
        {
            return null;
        }

        return state.TeamsById.Values
            .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(t => t.CreatedAtUtc)
            .Select(t =>
            {
                Guid[] members = state.PlayersBySessionId.Values
                    .Where(p => p.TeamId == t.TeamId)
                    .OrderBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(p => p.PublicPlayerId)
                    .Select(p => p.PublicPlayerId)
                    .ToArray();
                return t.ToDto(members);
            })
            .ToArray();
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
            ? RoomLeaderboardProjections.ComputeMaxRoundScore(state, gameRoundNumber)
            : 0;

        List<PlayerScoreSnapshotRecord> snapshots = new(state.PlayersBySessionId.Count);
        foreach (RoomPlayerState player in state.PlayersBySessionId.Values)
        {
            int roundScore = RoomLeaderboardProjections.GetPlayerRoundScore(state, player, gameRoundNumber);
            int gamePointsAwarded = state.ScoringMode == ScoringMode.Relative
                ? ScoreCalculator.CalculateRelativeGameScore(roundScore, maxRoundScore, state.Options.Scoring.RelativeRoundTargetPoints)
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
                remainingPoolTracksCount,
                plan.IsThemeRound,
                plan.SecretThemeAnswer,
                plan.ThemeRevealTimingOverride,
                plan.ThemeRewardTypeOverride,
                plan.SongDurationSecondsOverride));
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
            state.GetEffectiveSongsInRound(activeGameRound),
            state.CurrentRound.ReleaseYear);
    }

    public static HostUpNextSongDto? BuildHostUpNextSong(this RoomRuntimeState state)
    {
        if (state.Status == RoomStatus.Finished)
        {
            return null;
        }

        int nextGameRound;
        int nextSong;
        bool isNextRound;
        if (state.CurrentGameRoundNumber == 0)
        {
            nextGameRound = 1;
            nextSong = 1;
            isNextRound = false;
        }
        else
        {
            int effectiveSongs = state.GetEffectiveSongsInRound(state.CurrentGameRoundNumber);
            if (state.CurrentSongNumber < effectiveSongs)
            {
                nextGameRound = state.CurrentGameRoundNumber;
                nextSong = state.CurrentSongNumber + 1;
                isNextRound = false;
            }
            else if (state.CurrentGameRoundNumber < state.TotalRounds)
            {
                nextGameRound = state.CurrentGameRoundNumber + 1;
                nextSong = 1;
                isNextRound = true;
            }
            else
            {
                return null;
            }
        }

        RoomRoundPlanState? plan = state.GetRoundPlan(nextGameRound);
        if (plan is null || nextSong < 1 || nextSong > plan.QueuedTrackIds.Count)
        {
            return null;
        }

        Guid trackId = plan.QueuedTrackIds[nextSong - 1];
        if (!state.TrackMetadataById.TryGetValue(trackId, out SelectedTrack? track))
        {
            return null;
        }

        return new HostUpNextSongDto(
            track.TrackId,
            track.CleanTitle,
            track.ArtistName,
            track.AlbumArtUrl,
            track.ReleaseYear,
            track.ProviderType,
            nextGameRound,
            nextSong,
            isNextRound);
    }
}
