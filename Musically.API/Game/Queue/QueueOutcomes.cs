using Musically.API.Contracts;
using Musically.API.Game.Events;
using Musically.API.Hubs;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.RoomState;

namespace Musically.API.Game.Queue;

public sealed record ShrinkFinalizedRoundDispatch(
    Guid RoundId,
    DateTimeOffset CompletedAtUtc,
    SummaryDetailsDto Summary,
    CompleteRoundPersistenceOptions PersistenceOptions,
    bool GameEnded,
    int TotalRounds,
    IReadOnlyList<PlayerSummaryDto> Top15);

public sealed record QueueMutationDispatch(
    string RoomCode,
    RoomRoundPlanSpec UpdatedSpec,
    RoomQueueDto UpdatedQueue,
    SongContextDto? UpdatedSongContext = null,
    ShrinkFinalizedRoundDispatch? ShrinkFinalizedRound = null);

internal static class QueueOutcomeBuilder
{
    public static (SongContextDto? SongContext, ShrinkFinalizedRoundDispatch? ShrinkFinalized)
        BuildSongContextAndMaybeFinalizeOnShrink(
            RoomRuntimeState state,
            RoomRoundPlanState plan,
            DateTimeOffset nowUtc)
    {
        if (plan.GameRoundNumber != state.CurrentGameRoundNumber || state.CurrentRound is null)
        {
            return (null, null);
        }

        SongContextDto songContext = new(
            state.CurrentRound.RoundId,
            state.CurrentGameRoundNumber,
            state.TotalRounds,
            state.CurrentSongNumber,
            plan.EffectiveSongsCount,
            plan.PlaylistName,
            state.ScoringMode);

        // If currently in SongSummary and shrinking the queue completes the round,
        // finalize round scores immediately so RoundSummary / GameEnded stays mathematically consistent.
        if (state.Status != RoomStatus.SongSummary || state.CurrentSongNumber < plan.EffectiveSongsCount)
        {
            return (songContext, null);
        }

        bool isFinalRound = state.CurrentGameRoundNumber >= state.TotalRounds;
        RoomStatus nextStatus = isFinalRound ? RoomStatus.Finished : RoomStatus.RoundSummary;

        state.RecordAndApplyEvent(
            new QueueShrunkSummaryCompletedEvent(plan.GameRoundNumber, nextStatus),
            nowUtc);
        plan.IsCompleted = true;

        IReadOnlyList<PlayerScoreSnapshotRecord> snapshots = state.BuildPlayerScoreSnapshots(state.CurrentGameRoundNumber);
        SummaryDetailsDto summary = state.LastSummaryDetails!;

        CompleteRoundPersistenceOptions persistence = new(
            nextStatus,
            state.CurrentGameRoundNumber,
            state.CurrentSongNumber,
            PersistRoundSummaryScores: true,
            PlayerScores: snapshots);

        ShrinkFinalizedRoundDispatch finalized = new(
            state.CurrentRound.RoundId,
            nowUtc,
            summary,
            persistence,
            isFinalRound,
            state.TotalRounds,
            state.BuildTopLeaderboard(GameGroupNames.MaxLeaderboardEntries));

        return (songContext, finalized);
    }
}
