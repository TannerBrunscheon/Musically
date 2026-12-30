using Musically.API.Contracts;
using Musically.API.Game.Engine;

namespace Musically.API.Game.Events;

/// <summary>
/// [Layer 0] Pure control-event appliers (options, scoring overrides, kicks, queues) for <see cref="RoomEventReducer"/>.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
internal static class RoomControlEventApplier
{
    public static void ApplyRoomOptionsUpdated(RoomRuntimeState state, RoomEventEnvelope env, RoomOptionsUpdatedEvent evt)
    {
        state.Options = RoomOptionsNormalizer.NormalizeOptions(evt.Options);

        if (state.Options.Pacing.LockRoomAfterStart)
        {
            state.ShowJoinQrOverlay = false;
        }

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

        if (target.TeamId.HasValue && state.TeamsById.TryGetValue(target.TeamId.Value, out RoomTeamState? team))
        {
            int roundNum = Math.Max(1, evt.GameRoundNumber);
            int nextAdj = team.RoundAdjustmentsByRound.GetValueOrDefault(roundNum, 0) + evt.DeltaPoints;
            team.RoundAdjustmentsByRound[roundNum] = nextAdj;
            team.RoundTotalsByRound[roundNum] = TeamScoringHelper.ComputeTeamRoundTotal(state, team.TeamId, roundNum);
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
        state.QueueRevision++;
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
        state.QueueRevision++;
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

    public static void ApplyRoundPlanAdded(RoomRuntimeState state, RoundPlanAddedEvent evt)
    {
        foreach (SelectedTrack track in evt.ResolvedTracks)
        {
            state.TrackMetadataById[track.TrackId] = track;
        }

        state.TotalRounds = evt.NewTotalRounds;
        RoomRoundPlanState newPlan = new()
        {
            GameRoundNumber = evt.GameRoundNumber,
            ProviderType = evt.ProviderType,
            ExternalPlaylistId = evt.ExternalPlaylistId,
            PlaylistName = evt.PlaylistName,
            ConfiguredSongsCount = evt.ConfiguredSongsCount,
            EffectiveSongsCount = evt.EffectiveSongsCount,
            IsCappedToPlaylist = evt.IsCappedToPlaylist,
            PlaylistTrackIds = evt.PlaylistTrackIds.Count > 0 ? [.. evt.PlaylistTrackIds] : [],
            QueuedTrackIds = evt.QueuedTrackIds.Count > 0 ? [.. evt.QueuedTrackIds] : []
        };
        state.RoundPlans.RemoveAll(p => p.GameRoundNumber == evt.GameRoundNumber);
        state.RoundPlans.Add(newPlan);
        state.RoundPlans.Sort((a, b) => a.GameRoundNumber.CompareTo(b.GameRoundNumber));
        state.QueueRevision++;
        RefreshSummaryIfInSummaryPhase(state);
    }

    public static void ApplyRoundPlanRemoved(
        RoomRuntimeState state,
        RoomEventEnvelope env,
        RoundPlanRemovedEvent evt)
    {
        state.RoundPlans.RemoveAll(p => p.GameRoundNumber == evt.RemovedGameRoundNumber);
        foreach (RoomRoundPlanState plan in state.RoundPlans)
        {
            if (plan.GameRoundNumber > evt.RemovedGameRoundNumber)
            {
                plan.GameRoundNumber--;
            }
        }
        state.RoundPlans.Sort((a, b) => a.GameRoundNumber.CompareTo(b.GameRoundNumber));
        state.TotalRounds = evt.NewTotalRounds;
        state.QueueRevision++;

        if (evt.TransitionToStatus == RoomStatus.Finished)
        {
            int activeRound = Math.Max(1, state.CurrentGameRoundNumber);
            state.FinalizeRoundScores(activeRound, markCompleted: true);
            state.CompleteSummaryOnShrink(RoomStatus.Finished, summaryEnteredAtUtc: null);
            (SummaryDetailsDto summary, _) = state.BuildDualScoreboards(SummaryKind.Game, RoomStatus.Finished, state.CurrentRound);
            state.LastSummaryDetails = summary;
            _ = env;
        }
        else
        {
            RefreshSummaryIfInSummaryPhase(state);
        }
    }

    public static void ApplyStageJoinQrOverlaySet(RoomRuntimeState state, StageJoinQrOverlaySetEvent evt)
    {
        state.ShowJoinQrOverlay = evt.ShowJoinQrOverlay && !state.Options.Pacing.LockRoomAfterStart;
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
