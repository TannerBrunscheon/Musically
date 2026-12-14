using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Events;
using Musically.API.Hubs;
using Musically.API.Persistence.RoomState;
using Musically.API.Security;

namespace Musically.API.Game.Flow;

/// <summary>
/// [Layer 2] Pure round/song flow transition evaluators (reveal completion, scoreboards, round start prep, and summary transitions).
/// </summary>
[EngineLayer(EngineTier.Flow, "Pure round and song flow state decisions")]
internal static class GameFlowDecisions
{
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

    public static bool DecideNotifyStageRevealCompleted(
        RoomRuntimeState state,
        string displayToken,
        DateTimeOffset nowUtc)
    {
        if (string.IsNullOrWhiteSpace(state.DisplayTokenHash) ||
            !SecurityGuards.VerifyHostToken(displayToken, state.DisplayTokenHash))
        {
            throw new InvalidOperationException("Invalid or revoked stage display link.");
        }

        if (state.IsSummaryOrFinishedPhase && !state.ScoreboardRevealCompleted)
        {
            state.RecordAndApplyEvent(new ScoreboardRevealCompletedEvent(), nowUtc);
            return true;
        }

        return false;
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
        state.RoundSummaryEnteredAtUtc = null;

        return new StartRoundPreparation(
            nextRoundNumber,
            nextGameRoundNumber,
            nextSongNumber,
            roomProviderType,
            allowedTrackIds,
            preferredTrackId);
    }

    public static EndRoundTickAction TransitionToRoundSummary(
        RoomRuntimeState state,
        RoomRoundConfig round,
        DateTimeOffset nowUtc)
    {
        int activeRound = Math.Max(1, round.GameRoundNumber);
        int effectiveSongsInRound = state.GetEffectiveSongsInRound(activeRound);
        bool hasMoreSongsInRound = round.SongNumber < effectiveSongsInRound;
        bool hasMoreGameRounds = activeRound < state.TotalRounds;
        bool isGameFinished = !hasMoreSongsInRound && !hasMoreGameRounds;

        RoomStatus nextStatus = hasMoreSongsInRound
            ? RoomStatus.SongSummary
            : (isGameFinished ? RoomStatus.Finished : RoomStatus.RoundSummary);

        state.RecordAndApplyEvent(
            new RoundCompletedEvent(round.RoundId, activeRound, round.SongNumber, nextStatus),
            nowUtc);

        IReadOnlyList<PlayerScoreSnapshotRecord> snapshots = state.BuildPlayerScoreSnapshots(activeRound);
        SummaryDetailsDto summary = state.LastSummaryDetails!;
        IReadOnlyList<PlayerSummaryDto> legacyTop15 = state.BuildTopLeaderboard(GameGroupNames.MaxLeaderboardEntries);

        return new EndRoundTickAction(
            round.RoundId,
            round.CleanTitle,
            round.ArtistName,
            round.AlbumArtUrl,
            summary,
            isGameFinished,
            state.TotalRounds,
            snapshots,
            legacyTop15);
    }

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
            effectiveSongNum);
    }
}
