using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Persistence.RoomState;

namespace Musically.API.Game.Events;

/// <summary>
/// [Layer 0] Pure control-event appliers (options, scoring overrides, kicks, queues) for <see cref="RoomEventReducer"/>.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
internal static class RoomControlEventApplier
{
    public static void ApplyRoomOptionsUpdated(RoomRuntimeState state, RoomEventEnvelope env, RoomOptionsUpdatedEvent evt)
    {
        state.ScoringMode = evt.ScoringMode;
        state.EndSongEarlyEnabled = evt.EndSongEarlyEnabled;
        state.ScoreboardRevealIntervalMs = evt.ScoreboardRevealIntervalMs;
        state.AutoAdvanceEnabled = evt.AutoAdvanceEnabled;
        state.SummaryDurationMs = RoomRuntimeState.ClampSummaryDurationMs(evt.SummaryDurationMs);

        if (evt.ResetAutoAdvancing)
        {
            state.IsAutoAdvancing = false;
        }

        if (evt.ResetSummaryHoldTimer && state.IsSummaryPhase)
        {
            state.RoundSummaryEnteredAtUtc = env.OccurredAtUtc;
            if (state.ScoreboardRevealCompleted)
            {
                state.ScoreboardRevealCompletedAtUtc = env.OccurredAtUtc;
            }
        }
    }

    public static void ApplyScoreAdjusted(RoomRuntimeState state, ScoreAdjustedEvent evt)
    {
        if (!state.PlayersBySessionId.TryGetValue(evt.TargetPlayerSessionId, out RoomPlayerState? target))
        {
            return;
        }

        if (evt.IsActiveRound)
        {
            target.CurrentRoundScore = evt.NextRoundScore;
        }

        if (evt.PersistRoundSummaryScores)
        {
            target.RoundScoresByRound[evt.GameRoundNumber] = evt.NextRoundScore;
            state.RecomputeAllGameScores();
        }

        RefreshSummaryIfInSummaryPhase(state);
    }

    public static void ApplyPlayerKicked(RoomRuntimeState state, PlayerKickedEvent evt)
    {
        state.KickedSessionIds.Add(evt.TargetPlayerSessionId);
        if (evt.TargetUserId.HasValue)
        {
            state.KickedUserIds.Add(evt.TargetUserId.Value);
        }

        state.PlayersBySessionId.Remove(evt.TargetPlayerSessionId);
        state.SolvedTitlePlayers.Remove(evt.TargetPlayerSessionId);
        state.SolvedArtistPlayers.Remove(evt.TargetPlayerSessionId);
        state.WrongGuessLastAttemptUtc.Remove(evt.TargetPlayerSessionId);

        state.RecomputeAllGameScores();
        RefreshSummaryIfInSummaryPhase(state);
    }

    public static void ApplyRoundQueueUpdated(RoomRuntimeState state, RoundQueueUpdatedEvent evt)
    {
        if (evt.AdditionalTracks is { Count: > 0 })
        {
            foreach (SelectedTrack track in evt.AdditionalTracks)
            {
                state.TrackMetadataById[track.TrackId] = track;
            }
        }

        RoomRoundPlanState? plan = state.GetRoundPlan(evt.GameRoundNumber);
        if (plan is null)
        {
            return;
        }

        plan.QueuedTrackIds = [.. evt.QueuedTrackIds];
        plan.ConfiguredSongsCount = evt.ConfiguredSongsCount;
        plan.EffectiveSongsCount = evt.EffectiveSongsCount;
        plan.IsCappedToPlaylist = evt.IsCappedToPlaylist;
    }

    public static void ApplyRoundPlaylistUpdated(RoomRuntimeState state, RoundPlaylistUpdatedEvent evt)
    {
        foreach (SelectedTrack track in evt.ResolvedTracks)
        {
            state.TrackMetadataById[track.TrackId] = track;
        }

        RoomRoundPlanState? plan = state.GetRoundPlan(evt.GameRoundNumber);
        if (plan is null)
        {
            return;
        }

        plan.ProviderType = evt.ProviderType;
        plan.ExternalPlaylistId = evt.ExternalPlaylistId;
        plan.PlaylistName = evt.PlaylistName;
        plan.PlaylistTrackIds = evt.PlaylistTrackIds.Count > 0 ? [.. evt.PlaylistTrackIds] : [];
        plan.QueuedTrackIds = [.. evt.QueuedTrackIds];
        plan.ConfiguredSongsCount = evt.ConfiguredSongsCount;
        plan.EffectiveSongsCount = evt.EffectiveSongsCount;
        plan.IsCappedToPlaylist = evt.IsCappedToPlaylist;
    }

    public static void ApplyQueueShrunkSummaryCompleted(
        RoomRuntimeState state,
        RoomEventEnvelope env,
        QueueShrunkSummaryCompletedEvent evt)
    {
        RoomRoundPlanState? plan = state.GetRoundPlan(evt.GameRoundNumber);
        if (plan is not null)
        {
            plan.IsCompleted = true;
        }

        bool isFinalRound = evt.NextStatus == RoomStatus.Finished;
        SummaryKind summaryKind = isFinalRound ? SummaryKind.Game : SummaryKind.Round;

        state.FinalizeRoundScores(state.CurrentGameRoundNumber, markCompleted: true);
        state.CompleteSummaryOnShrink(evt.NextStatus, isFinalRound ? null : env.OccurredAtUtc);
        (SummaryDetailsDto summary, _) = state.BuildDualScoreboards(summaryKind, evt.NextStatus, state.CurrentRound);
        state.LastSummaryDetails = summary;
    }

    private static void RefreshSummaryIfInSummaryPhase(RoomRuntimeState state)
    {
        if (!state.IsSummaryOrFinishedPhase)
        {
            return;
        }

        SummaryKind summaryKind = state.Status switch
        {
            RoomStatus.SongSummary => SummaryKind.Song,
            RoomStatus.RoundSummary => SummaryKind.Round,
            _ => SummaryKind.Game
        };
        (SummaryDetailsDto preview, _) = state.BuildDualScoreboards(summaryKind, state.Status, state.CurrentRound);
        state.LastSummaryDetails = preview;
    }
}
