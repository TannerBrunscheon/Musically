using Musically.API.Contracts;
using Musically.API.Hubs;
using Musically.API.Persistence.RoomState;
using Musically.API.Security;

namespace Musically.API.Game.Flow;

internal sealed record StartRoundPreparation(
    int NextRoundNumber,
    int NextGameRoundNumber,
    int NextSongNumber,
    string ProviderType,
    IReadOnlyCollection<Guid>? AllowedTrackIds,
    Guid? PreferredTrackId);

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
            state.ScoreboardRevealCompleted = true;
            state.ScoreboardRevealCompletedAtUtc = nowUtc;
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
            state.ScoreboardRevealCompleted = true;
            state.ScoreboardRevealCompletedAtUtc = nowUtc;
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
        state.PausedAtUtc = null;
        state.ScoreboardRevealCompleted = false;
        state.ScoreboardRevealCompletedAtUtc = null;
        state.IsAutoAdvancing = false;

        int activeRound = Math.Max(1, round.GameRoundNumber);
        int effectiveSongsInRound = state.GetEffectiveSongsInRound(activeRound);
        bool hasMoreSongsInRound = round.SongNumber < effectiveSongsInRound;
        bool hasMoreGameRounds = activeRound < state.TotalRounds;
        bool isGameFinished = !hasMoreSongsInRound && !hasMoreGameRounds;

        RoomRoundPlanState? plan = state.GetRoundPlan(activeRound);
        if (plan is not null)
        {
            plan.PlayedSongsCount = Math.Max(plan.PlayedSongsCount, round.SongNumber);
            if (!hasMoreSongsInRound)
            {
                plan.IsCompleted = true;
            }
        }

        SummaryKind summaryKind;
        RoomStatus nextStatus;
        IReadOnlyList<PlayerScoreSnapshotRecord> snapshots;

        if (hasMoreSongsInRound)
        {
            summaryKind = SummaryKind.Song;
            nextStatus = RoomStatus.SongSummary;
            snapshots = state.BuildPlayerScoreSnapshots(activeRound);
        }
        else
        {
            summaryKind = isGameFinished ? SummaryKind.Game : SummaryKind.Round;
            nextStatus = isGameFinished ? RoomStatus.Finished : RoomStatus.RoundSummary;
            snapshots = state.FinalizeRoundScores(activeRound, markCompleted: true);
        }

        state.CompleteActiveSong(nextStatus, isGameFinished ? null : nowUtc);
        (SummaryDetailsDto summary, _) = state.BuildDualScoreboards(summaryKind, nextStatus, round);
        state.LastSummaryDetails = summary;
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
}
