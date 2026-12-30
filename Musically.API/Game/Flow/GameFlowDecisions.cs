using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Events;
using Musically.API.Game.Shared;
using Musically.API.Security;

namespace Musically.API.Game.Flow;

/// <summary>
/// [Layer 2] Pure round/song flow transition evaluators (reveal completion, scoreboards, round start prep, and summary transitions).
/// </summary>
[EngineLayer(EngineTier.Feature, "Pure round and song flow state decisions")]
internal static class GameFlowDecisions
{
    public static CommitStartedRoundDispatch DecideCommitStartedRound(
        RoomRuntimeState state,
        Guid hostUserId,
        string? hostToken,
        StartedRoundRecord started,
        SelectedTrack resolvedTrack,
        StartRoundPreparation prep,
        DateTimeOffset nowUtc)
    {
        if (state.Status == RoomStatus.Finished ||
            !state.IsStartingRound ||
            prep.StartGeneration != state.ActiveStartGeneration)
        {
            throw new InvalidOperationException("Round start attempt was superseded or the game has already finished.");
        }

        int effectiveGameRound = started.GameRoundNumber > 0 ? started.GameRoundNumber : prep.NextGameRoundNumber;
        RoomRoundPlanState? roundPlan = state.GetRoundPlan(effectiveGameRound);
        int configuredDurationSeconds = roundPlan?.SongDurationSecondsOverride ?? state.Options.Pacing.SongDurationSeconds;
        int effectiveDurationMs = RoomOptionsNormalizer.ResolveEffectiveSongDurationMs(
            resolvedTrack.DurationMs,
            configuredDurationSeconds);
        SelectedTrack effectiveTrack = resolvedTrack.DurationMs == effectiveDurationMs
            ? resolvedTrack
            : resolvedTrack with { DurationMs = effectiveDurationMs };

        RoomRoundConfig roundConfig = BuildRoundConfig(started, effectiveTrack, prep);

        if (state.HostUserId == Guid.Empty)
        {
            state.HostUserId = hostUserId;
            if (!string.IsNullOrWhiteSpace(hostToken))
            {
                state.HostTokenHash = SecurityGuards.HashHostToken(hostToken);
            }
        }

        state.RecordAndApplyEvent(
            new RoundStartedEvent(
                roundConfig.RoundId,
                roundConfig.RoundNumber,
                roundConfig.GameRoundNumber,
                roundConfig.SongNumber,
                effectiveTrack,
                roundConfig.RevealSeed),
            nowUtc);

        HostActiveSongDto? hostActiveSong = state.BuildHostActiveSong();
        HostUpNextSongDto? hostUpNextSong = state.BuildHostUpNextSong();
        RoomQueueDto? updatedQueue = state.RoundPlans.Count > 0 ? state.BuildRoomQueue() : null;
        return new CommitStartedRoundDispatch(roundConfig, hostActiveSong, updatedQueue, hostUpNextSong);
    }

    public static void DecideCompleteScoreboardReveal(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        DateTimeOffset nowUtc)
    {
        if (!state.ScoreboardRevealCompleted)
        {
            state.RecordAndApplyEvent(new ScoreboardRevealCompletedEvent(), nowUtc);
        }
        _ = hostUserId;
        _ = hostToken;
    }

    public static bool DecideSetStageJoinQrOverlay(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        bool showJoinQrOverlay,
        DateTimeOffset nowUtc)
    {
        _ = hostUserId;
        _ = hostToken;

        if (showJoinQrOverlay)
        {
            if (state.Options.Pacing.LockRoomAfterStart)
            {
                throw new InvalidOperationException("Cannot show the Join QR overlay while the room is locked after start.");
            }

            if (state.Status is not (RoomStatus.Paused or RoomStatus.SongSummary or RoomStatus.RoundSummary))
            {
                throw new InvalidOperationException("The Join QR overlay can only be shown during Paused, Song Summary, or Round Summary.");
            }
        }

        if (state.ShowJoinQrOverlay == showJoinQrOverlay)
        {
            return false;
        }

        state.RecordAndApplyEvent(new StageJoinQrOverlaySetEvent(showJoinQrOverlay), nowUtc);
        return true;
    }

    public static RoomScoreboardsDto BuildRoomScoreboards(RoomRuntimeState state)
    {
        SummaryKind kind = state.Status switch
        {
            RoomStatus.SongSummary => SummaryKind.Song,
            RoomStatus.RoundSummary => SummaryKind.Round,
            RoomStatus.Finished => SummaryKind.Game,
            _ => state.CurrentSongNumber > 0 ? SummaryKind.Song : SummaryKind.Game
        };
        (_, RoomScoreboardsDto full) = state.BuildDualScoreboards(kind, state.Status, state.CurrentRound);
        return full;
    }

    public static StartRoundPreparation PrepareStartNextRound(
        RoomRuntimeState state,
        Guid hostUserId,
        string? hostToken,
        bool allowAutoAdvance)
    {
        if (!allowAutoAdvance)
        {
            if (state.HostUserId != Guid.Empty &&
                (state.HostUserId != hostUserId || !SecurityGuards.VerifyHostToken(hostToken, state.HostTokenHash)))
            {
                throw new InvalidOperationException("Invalid host credentials for this room.");
            }

            if (state.IsAutoAdvancing)
            {
                throw new InvalidOperationException("Round transition is already in progress.");
            }
        }

        if (state.IsStartingRound)
        {
            throw new InvalidOperationException("Round transition is already in progress.");
        }

        if (!state.CanStartNextRound)
        {
            throw new InvalidOperationException($"Cannot start next round while room status is {state.Status}.");
        }

        int nextGameRoundNumber;
        int nextSongNumber;
        if (state.CurrentGameRoundNumber == 0)
        {
            if (state.DisplayConnectionIds.Count == 0)
            {
                throw new InvalidOperationException("Connect a Stage Display before starting Round 1.");
            }

            nextGameRoundNumber = 1;
            nextSongNumber = 1;
        }
        else
        {
            int effectiveSongsInRound = state.GetEffectiveSongsInRound(state.CurrentGameRoundNumber);
            if (state.CurrentSongNumber < effectiveSongsInRound)
            {
                nextGameRoundNumber = state.CurrentGameRoundNumber;
                nextSongNumber = state.CurrentSongNumber + 1;
            }
            else
            {
                if (state.CurrentGameRoundNumber >= state.TotalRounds)
                {
                    throw new InvalidOperationException("All rounds in this game have already been played.");
                }

                nextGameRoundNumber = state.CurrentGameRoundNumber + 1;
                nextSongNumber = 1;
            }
        }

        int nextRoundNumber = state.CurrentRoundNumber + 1;
        RoomRoundPlanState? roundPlan = state.GetRoundPlan(nextGameRoundNumber);
        string roomProviderType = roundPlan is not null && !string.IsNullOrWhiteSpace(roundPlan.ProviderType)
            ? roundPlan.ProviderType
            : (string.IsNullOrWhiteSpace(state.ProviderType) ? "local" : state.ProviderType);
        IReadOnlyCollection<Guid>? allowedTrackIds = roundPlan?.PlaylistTrackIds ?? state.PlaylistTrackIds;
        Guid? preferredTrackId = null;
        if (roundPlan?.QueuedTrackIds is { Count: > 0 } queued &&
            nextSongNumber - 1 >= 0 &&
            nextSongNumber - 1 < queued.Count)
        {
            preferredTrackId = queued[nextSongNumber - 1];
        }

        state.IsStartingRound = true;
        state.ActiveStartGeneration++;
        state.RoundSummaryEnteredAtUtc = null;

        return new StartRoundPreparation(
            nextRoundNumber,
            nextGameRoundNumber,
            nextSongNumber,
            roomProviderType,
            allowedTrackIds,
            preferredTrackId,
            state.ActiveStartGeneration);
    }

    public static EndRoundTickAction TransitionToRoundSummary(
        RoomRuntimeState state,
        RoomRoundConfig round,
        DateTimeOffset nowUtc) =>
        RoundEndTransition.TransitionToRoundSummary(state, round, nowUtc);

    public static RoomRoundConfig BuildRoundConfig(
        StartedRoundRecord started,
        SelectedTrack resolvedTrack,
        StartRoundPreparation prep)
    {
        string cleanTitle = string.IsNullOrWhiteSpace(resolvedTrack.CleanTitle)
            ? TitleSanitizer.Sanitize(resolvedTrack.RawTitle)
            : resolvedTrack.CleanTitle;

        CombinedRevealSchedule schedule = RevealScheduleBuilder.BuildCombined(
            cleanTitle,
            resolvedTrack.ArtistName,
            resolvedTrack.DurationMs,
            new Random(started.RevealSeed));

        int effectiveGameRound = started.GameRoundNumber > 0 ? started.GameRoundNumber : prep.NextGameRoundNumber;
        int effectiveSongNum = started.SongNumber > 0 ? started.SongNumber : prep.NextSongNumber;

        return new RoomRoundConfig(
            started.RoundId,
            started.RoundNumber,
            resolvedTrack.TrackId,
            resolvedTrack.ProviderType,
            resolvedTrack.PlaybackUri,
            resolvedTrack.RawTitle,
            cleanTitle,
            resolvedTrack.ArtistName,
            resolvedTrack.AlbumArtUrl,
            resolvedTrack.StartOffsetMs,
            resolvedTrack.DurationMs,
            started.RevealSeed,
            schedule.InitialTitleMask,
            schedule.InitialArtistMask,
            schedule,
            effectiveGameRound,
            effectiveSongNum,
            resolvedTrack.ReleaseYear);
    }
}

/// <summary>
/// [Layer 2] Commit-started-round outcome holding the resolved round configuration and host broadcast payloads.
/// </summary>
[EngineLayer(EngineTier.Feature, "Commit-started-round decision payload")]
internal sealed record CommitStartedRoundDispatch(
    RoomRoundConfig RoundConfig,
    HostActiveSongDto? HostActiveSong,
    RoomQueueDto? UpdatedQueue,
    HostUpNextSongDto? HostUpNextSong = null);
