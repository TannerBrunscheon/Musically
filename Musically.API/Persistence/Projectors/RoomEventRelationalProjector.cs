using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Game.Events;
using Musically.API.Persistence.Leagues;
using Musically.API.Persistence.RoomState;
using Npgsql;

namespace Musically.API.Persistence.Projectors;

/// <summary>
/// Sequence-ordered relational projector driven asynchronously by <see cref="RoomEventPersistenceHostedService"/>
/// (and synchronously in InMemory tests) so game flow and grain handlers stay free of inline SQL writes.
/// </summary>
public sealed class RoomEventRelationalProjector(
    IRoomEventProjectorBackend backend,
    IRoundStore roundStore,
    IPlaybackStateStore playbackStateStore,
    IRoomLifecycleStore roomLifecycleStore,
    IModerationStore moderationStore,
    IPlayerPresenceStore playerPresenceStore,
    ILogger<RoomEventRelationalProjector>? logger = null,
    ILeagueStandingsStore? leagueStandingsStore = null,
    ISeasonStore? seasonStore = null) : IRoomEventRelationalProjector
{
    private readonly ILogger<RoomEventRelationalProjector> _logger = logger ?? NullLogger<RoomEventRelationalProjector>.Instance;

    public async Task ProjectEventsAsync(
        IReadOnlyList<ProjectedRoomEventItem> items,
        CancellationToken cancellationToken = default)
    {
        if (items.Count == 0)
        {
            return;
        }

        List<ProjectedRoomEventItem> pendingSolves = [];
        foreach (ProjectedRoomEventItem item in items.OrderBy(i => i.Envelope.RoomCode, StringComparer.Ordinal).ThenBy(i => i.Envelope.Seq))
        {
            if (item.Envelope.Payload.Value is PartSolvedEvent)
            {
                pendingSolves.Add(item);
                continue;
            }

            if (pendingSolves.Count > 0)
            {
                await FlushSolvesSafelyAsync(pendingSolves, cancellationToken);
                pendingSolves.Clear();
            }

            await ProjectSingleSafelyAsync(item, cancellationToken);
        }

        if (pendingSolves.Count > 0)
        {
            await FlushSolvesSafelyAsync(pendingSolves, cancellationToken);
        }
    }

    private async Task FlushSolvesSafelyAsync(
        IReadOnlyList<ProjectedRoomEventItem> solves,
        CancellationToken cancellationToken)
    {
        try
        {
            await backend.ProjectPartSolvedBatchAsync(solves, cancellationToken);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.ForeignKeyViolation)
        {
            _logger.LogDebug(ex, "Skipped solve batch relational projection due to missing/deleted room FK.");
        }
    }

    private async Task ProjectSingleSafelyAsync(
        ProjectedRoomEventItem item,
        CancellationToken cancellationToken)
    {
        try
        {
            await ProjectSingleAsync(item, cancellationToken);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.ForeignKeyViolation)
        {
            _logger.LogDebug(
                ex,
                "Skipped relational projection for missing/deleted room {RoomCode} on {EventType}.",
                item.Envelope.RoomCode,
                item.Envelope.Payload.Value?.GetType().Name);
        }
    }

    private Task ProjectSingleAsync(
        ProjectedRoomEventItem item,
        CancellationToken cancellationToken)
    {
        RoomEventEnvelope env = item.Envelope;
        RoomRelationalProjection? proj = item.Projection;
        string roomCode = env.RoomCode;

        return env.Payload.Value switch
        {
            RoundStartedEvent rs => backend.ProjectStartedRoundAsync(env, rs, cancellationToken),

            PlaybackStartedEvent ps => playbackStateStore.MarkPlaybackStartedAsync(
                roomCode, ps.RoundId, env.OccurredAtUtc, cancellationToken),

            PlaybackPausedEvent pp => playbackStateStore.MarkRoundPausedAsync(
                roomCode, pp.RoundId, env.OccurredAtUtc, pp.LastKnownAudioOffsetMs, cancellationToken),

            PlaybackResumedEvent pr => playbackStateStore.MarkRoundResumedAsync(
                roomCode,
                pr.RoundId,
                proj?.PausedDurationMs ?? (int)Math.Clamp(pr.PausedDeltaMs, 0, int.MaxValue),
                proj?.LastKnownAudioOffsetMs ?? 0,
                cancellationToken),

            PlaybackDriftAdjustedEvent pd when Math.Abs(pd.DeltaMs) > RoomRuntimeState.DriftThresholdMs =>
                playbackStateStore.UpdatePlaybackOffsetAsync(
                    roomCode,
                    pd.RoundId,
                    proj?.DriftAdjustmentMs ?? (int)Math.Clamp(pd.DeltaMs, int.MinValue, int.MaxValue),
                    proj?.LastKnownAudioOffsetMs ?? pd.AudioCurrentTimeMs,
                    cancellationToken),

            RoundCompletedEvent rc => proj?.RoundCompletion is { RoundId: var compRoundId } comp && compRoundId != Guid.Empty
                ? roundStore.CompleteRoundAsync(
                    roomCode,
                    compRoundId,
                    env.OccurredAtUtc,
                    new CompleteRoundPersistenceOptions(
                        comp.NextRoomStatus,
                        comp.GameRoundNumber,
                        comp.SongNumber,
                        comp.PersistRoundSummaryScores,
                        comp.PlayerScores),
                    cancellationToken)
                : backend.ProjectRoomStatusAsync(roomCode, rc.NextStatus, cancellationToken),

            QueueShrunkSummaryCompletedEvent qs => proj?.RoundCompletion is { RoundId: var qRoundId } qComp && qRoundId != Guid.Empty
                ? roundStore.CompleteRoundAsync(
                    roomCode,
                    qRoundId,
                    env.OccurredAtUtc,
                    new CompleteRoundPersistenceOptions(
                        qComp.NextRoomStatus,
                        qComp.GameRoundNumber,
                        qComp.SongNumber,
                        qComp.PersistRoundSummaryScores,
                        qComp.PlayerScores),
                    cancellationToken)
                : backend.ProjectRoomStatusAsync(roomCode, qs.NextStatus, cancellationToken),

            RoomOptionsUpdatedEvent ro => roomLifecycleStore.UpdateRoomOptionsAsync(
                new RoomOptionsPersistenceRequest(
                    roomCode,
                    ro.Options.Scoring.ScoringMode,
                    ro.Options.Pacing.EndSongEarlyMode != EndSongEarlyMode.Off,
                    ro.Options.AutoAdvanceEnabled,
                    ro.Options.SummaryDurationMs,
                    ro.Options.ScoreboardRevealIntervalMs),
                cancellationToken),

            ScoreAdjustedEvent sa when proj?.ScoreAdjustment is { } adj => moderationStore.PersistScoreAdjustmentAsync(
                new ScoreAdjustmentPersistenceRequest(
                    roomCode,
                    sa.TargetPlayerSessionId,
                    sa.TargetPublicPlayerId,
                    sa.GameRoundNumber,
                    sa.DeltaPoints,
                    sa.NextRoundScore,
                    sa.Reason,
                    sa.HostUserId,
                    adj.UpdateActiveRoundScore,
                    sa.PersistRoundSummaryScores,
                    adj.AllPlayerScores),
                cancellationToken),

            PlayerKickedEvent pk when proj?.PlayerKick is { } kick => moderationStore.PersistPlayerKickAsync(
                new KickPlayerPersistenceRequest(
                    roomCode,
                    pk.TargetPlayerSessionId,
                    pk.TargetPublicPlayerId,
                    pk.TargetUserId,
                    pk.TargetDisplayName,
                    pk.HostUserId,
                    pk.Reason,
                    kick.RecomputedGameRounds,
                    kick.RemainingRoundSnapshots,
                    kick.RemainingTotalScores),
                cancellationToken),

            RoundQueueUpdatedEvent when proj?.UpdatedPlanSpec is { } updatedSpec =>
                roundStore.UpdateRoundPlanConfigAsync(roomCode, updatedSpec, cancellationToken),

            RoundThemeConfigUpdatedEvent when proj?.UpdatedPlanSpec is { } themeSpec =>
                roundStore.UpdateRoundPlanConfigAsync(roomCode, themeSpec, cancellationToken),

            RoundPlaylistUpdatedEvent rp => roundStore.UpdateRoundPlanConfigAsync(
                roomCode,
                proj?.UpdatedPlanSpec ?? new RoomRoundPlanSpec(
                    rp.GameRoundNumber,
                    rp.ProviderType,
                    rp.ExternalPlaylistId,
                    rp.PlaylistName,
                    rp.ConfiguredSongsCount,
                    rp.EffectiveSongsCount,
                    rp.IsCappedToPlaylist,
                    rp.PlaylistTrackIds,
                    rp.QueuedTrackIds),
                cancellationToken),

            RoundPlanAddedEvent when proj?.RoundPlansSync is { } syncAdd =>
                roundStore.SyncRoundPlansAndTotalRoundsAsync(roomCode, syncAdd.TotalRounds, syncAdd.Plans, cancellationToken),

            RoundPlanRemovedEvent => ProjectRoundPlanRemovedAsync(roomCode, env.OccurredAtUtc, proj, cancellationToken),

            PlayerDisconnectedEvent pd => playerPresenceStore.UpdatePlayerConnectionAsync(
                roomCode, pd.PlayerSessionId, isConnected: false, cancellationToken),

            PlayerJoinedEvent pj => backend.ProjectPlayerJoinedAsync(roomCode, pj, cancellationToken),

            PlayerClaimedEvent pc => backend.ProjectPlayerClaimedAsync(roomCode, pc, cancellationToken),

            HostTokenRecoveredEvent htr => backend.ProjectHostTokenRecoveredAsync(
                roomCode, htr.NewHostTokenHash, cancellationToken),

            DisplayTokenRotatedEvent dtr => roomLifecycleStore.UpdateDisplayTokenHashAsync(
                roomCode, dtr.DisplayTokenHash, cancellationToken),

            GameFinishedEvent => ProjectGameFinishedAsync(roomCode, env.OccurredAtUtc, proj, cancellationToken),

            _ => Task.CompletedTask
        };
    }

    private async Task ProjectGameFinishedAsync(
        string roomCode,
        DateTimeOffset occurredAtUtc,
        RoomRelationalProjection? proj,
        CancellationToken cancellationToken)
    {
        await roomLifecycleStore.FinishRoomAsync(roomCode, cancellationToken);

        if (leagueStandingsStore is not null && proj?.LeagueMatchResults is { Entries.Count: > 0 } lmr)
        {
            LeagueMatchResultFact[] facts = lmr.Entries
                .Select(e => new LeagueMatchResultFact(
                    roomCode,
                    lmr.LeagueId,
                    lmr.CountsTowardStandings,
                    lmr.CompetitionFormat,
                    e.EntityType,
                    e.EntityId,
                    e.EntityName,
                    e.FinalPoints,
                    e.FinalRank,
                    occurredAtUtc,
                    e.ParticipantUserIds,
                    e.IsSoloEntity))
                .ToArray();

            await leagueStandingsStore.PersistMatchResultsAsync(facts, cancellationToken);

            if (seasonStore is not null)
            {
                SeasonSummaryDto? openSeason = await seasonStore.GetOpenSeasonAsync(lmr.LeagueId, cancellationToken);
                if (openSeason is not null)
                {
                    LeagueDetailDto syntheticLeague = new(
                        lmr.LeagueId,
                        Guid.Empty,
                        string.Empty,
                        string.Empty,
                        null,
                        new LeagueSettingsDto(CompetitionFormat: lmr.CompetitionFormat, LeagueAutoEnroll: true, SeasonsEnabled: true),
                        new RoomOptionsDto(),
                        occurredAtUtc,
                        occurredAtUtc);
                    await seasonStore.AttachAndLockOnMatchCompletedAsync(
                        syntheticLeague,
                        roomCode,
                        lmr.CountsTowardStandings,
                        facts,
                        cancellationToken);
                }
            }
        }
    }

    private async Task ProjectRoundPlanRemovedAsync(
        string roomCode,
        DateTimeOffset occurredAtUtc,
        RoomRelationalProjection? proj,
        CancellationToken cancellationToken)
    {
        if (proj?.RoundPlansSync is { } sync)
        {
            await roundStore.SyncRoundPlansAndTotalRoundsAsync(roomCode, sync.TotalRounds, sync.Plans, cancellationToken);
        }

        if (proj?.RoundCompletion is { RoundId: var compRoundId } comp && compRoundId != Guid.Empty)
        {
            await roundStore.CompleteRoundAsync(
                roomCode,
                compRoundId,
                occurredAtUtc,
                new CompleteRoundPersistenceOptions(
                    comp.NextRoomStatus,
                    comp.GameRoundNumber,
                    comp.SongNumber,
                    comp.PersistRoundSummaryScores,
                    comp.PlayerScores),
                cancellationToken);
        }
    }
}
