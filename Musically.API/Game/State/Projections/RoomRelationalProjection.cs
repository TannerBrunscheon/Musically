using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Events;

namespace Musically.API.Game;

/// <summary>
/// [Layer 0] Post-apply relational projection sidecar attached to <see cref="RoomEventEnvelope"/>
/// when flushing <see cref="IRoomEventSink"/> batches without bloating persisted <c>room_events</c> JSONB.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record RoomRelationalProjection(
    int? AuthoritativeTotalScore = null,
    string? DisplayName = null,
    int? RoundNumber = null,
    int? PausedDurationMs = null,
    int? DriftAdjustmentMs = null,
    int? LastKnownAudioOffsetMs = null,
    RoundCompletionProjection? RoundCompletion = null,
    ScoreAdjustmentProjection? ScoreAdjustment = null,
    PlayerKickProjection? PlayerKick = null,
    RoomRoundPlanSpec? UpdatedPlanSpec = null,
    RoundPlansSyncProjection? RoundPlansSync = null,
    LeagueMatchResultsProjection? LeagueMatchResults = null)
{
    public static RoomRelationalProjection? Capture(RoomRuntimeState state, RoomEvent payload)
    {
        ArgumentNullException.ThrowIfNull(state);

        return payload.Value switch
        {
            PartSolvedEvent ps => new RoomRelationalProjection(
                AuthoritativeTotalScore: state.PlayersBySessionId.TryGetValue(ps.PlayerSessionId, out RoomPlayerState? p)
                    ? p.TotalScore
                    : ps.PointsAwarded,
                DisplayName: ps.DisplayName,
                RoundNumber: state.CurrentRoundNumber),

            PlaybackResumedEvent => new RoomRelationalProjection(
                PausedDurationMs: (int)Math.Clamp(state.PausedDurationMs, 0, int.MaxValue),
                LastKnownAudioOffsetMs: state.LastKnownAudioOffsetMs),

            PlaybackDriftAdjustedEvent => new RoomRelationalProjection(
                DriftAdjustmentMs: (int)Math.Clamp(state.DriftAdjustmentMs, int.MinValue, int.MaxValue),
                LastKnownAudioOffsetMs: state.LastKnownAudioOffsetMs),

            RoundCompletedEvent rc => new RoomRelationalProjection(
                RoundCompletion: new RoundCompletionProjection(
                    rc.RoundId,
                    rc.NextStatus,
                    Math.Max(1, rc.GameRoundNumber),
                    rc.SongNumber,
                    PersistRoundSummaryScores: rc.NextStatus != RoomStatus.SongSummary,
                    state.BuildPlayerScoreSnapshots(Math.Max(1, rc.GameRoundNumber)))),

            QueueShrunkSummaryCompletedEvent qs => new RoomRelationalProjection(
                RoundCompletion: new RoundCompletionProjection(
                    state.CurrentRound?.RoundId ?? Guid.Empty,
                    qs.NextStatus,
                    Math.Max(1, qs.GameRoundNumber),
                    state.CurrentSongNumber,
                    PersistRoundSummaryScores: true,
                    state.BuildPlayerScoreSnapshots(Math.Max(1, qs.GameRoundNumber)))),

            ScoreAdjustedEvent sa => new RoomRelationalProjection(
                ScoreAdjustment: new ScoreAdjustmentProjection(
                    sa.IsActiveRound,
                    state.BuildPlayerScoreSnapshots(sa.GameRoundNumber))),

            PlayerKickedEvent pk => CaptureKick(state, pk),

            RoundQueueUpdatedEvent rq => CapturePlan(state, rq.GameRoundNumber),

            RoundPlaylistUpdatedEvent rp => CapturePlan(state, rp.GameRoundNumber),

            RoundThemeConfigUpdatedEvent rt => CapturePlan(state, rt.GameRoundNumber),

            GameFinishedEvent => CaptureLeagueMatchResults(state),

            RoundPlanAddedEvent => CaptureRoundPlansSync(state),

            RoundPlanRemovedEvent rpr => CaptureRoundPlansSync(
                state,
                rpr.TransitionToStatus == RoomStatus.Finished
                    ? new RoundCompletionProjection(
                        state.CurrentRound?.RoundId ?? Guid.Empty,
                        RoomStatus.Finished,
                        Math.Max(1, state.CurrentGameRoundNumber),
                        state.CurrentSongNumber,
                        PersistRoundSummaryScores: true,
                        state.BuildPlayerScoreSnapshots(Math.Max(1, state.CurrentGameRoundNumber)))
                    : null),

            _ => null
        };
    }

    private static RoomRelationalProjection CaptureKick(RoomRuntimeState state, PlayerKickedEvent pk)
    {
        HashSet<int> completedRounds = [];
        foreach (RoomPlayerState remaining in state.PlayersBySessionId.Values)
        {
            foreach (int roundNumber in remaining.RoundScoresByRound.Keys)
            {
                completedRounds.Add(roundNumber);
            }
        }

        List<(int GameRoundNumber, PlayerScoreSnapshotRecord Snapshot)> roundSnapshots = [];
        foreach (int roundNumber in completedRounds.OrderBy(x => x))
        {
            foreach (PlayerScoreSnapshotRecord snap in state.BuildPlayerScoreSnapshots(roundNumber))
            {
                roundSnapshots.Add((roundNumber, snap));
            }
        }

        (string PlayerSessionId, int TotalScore)[] remainingTotals = state.PlayersBySessionId.Values
            .Select(p => (p.PlayerSessionId, p.TotalScore))
            .ToArray();

        return new RoomRelationalProjection(
            PlayerKick: new PlayerKickProjection(
                pk.TargetPlayerSessionId,
                completedRounds.OrderBy(x => x).ToArray(),
                roundSnapshots,
                remainingTotals));
    }

    private static RoomRelationalProjection? CapturePlan(RoomRuntimeState state, int gameRoundNumber)
    {
        RoomRoundPlanState? plan = state.GetRoundPlan(gameRoundNumber);
        if (plan is null)
        {
            return null;
        }

        return new RoomRelationalProjection(UpdatedPlanSpec: plan.ToSpec());
    }

    private static RoomRelationalProjection CaptureRoundPlansSync(
        RoomRuntimeState state,
        RoundCompletionProjection? completion = null)
    {
        RoomRoundPlanSpec[] specs = state.RoundPlans
            .OrderBy(p => p.GameRoundNumber)
            .Select(p => p.ToSpec())
            .ToArray();

        return new RoomRelationalProjection(
            RoundCompletion: completion,
            RoundPlansSync: new RoundPlansSyncProjection(state.TotalRounds, specs));
    }

    private static RoomRelationalProjection? CaptureLeagueMatchResults(RoomRuntimeState state)
    {
        if (!state.LeagueId.HasValue)
        {
            return null;
        }

        Guid leagueId = state.LeagueId.Value;
        bool isTeamFormat = state.MatchSettings.CompetitionFormat == CompetitionFormat.Teams;
        List<LeagueMatchResultEntryProjection> entries = [];

        if (isTeamFormat)
        {
            var rankedTeams = state.TeamsById.Values
                .Select(t => new
                {
                    Team = t,
                    Total = t.RoundTotalsByRound.Values.Sum() + t.ThemeBonusByRound.Values.Sum(),
                    Members = state.PlayersBySessionId.Values
                        .Where(p => p.TeamId == t.TeamId && p.UserId.HasValue)
                        .Select(p => p.UserId!.Value)
                        .Distinct()
                        .ToArray()
                })
                .OrderByDescending(x => x.Total)
                .ThenBy(x => x.Team.Name, StringComparer.Ordinal)
                .ToList();

            int rank = 1;
            foreach (var row in rankedTeams)
            {
                entries.Add(new LeagueMatchResultEntryProjection(
                    LeagueEntityType.Team,
                    row.Team.TeamId,
                    row.Team.Name,
                    row.Total,
                    rank++,
                    row.Members,
                    IsSoloEntity: row.Members.Length <= 1));
            }

            // Players not assigned to a team in a Team League compete as a team of 1.
            var soloInTeamLeague = state.PlayersBySessionId.Values
                .Where(p => !p.TeamId.HasValue && p.UserId.HasValue)
                .OrderByDescending(p => p.TotalScore)
                .ToList();
            foreach (RoomPlayerState solo in soloInTeamLeague)
            {
                entries.Add(new LeagueMatchResultEntryProjection(
                    LeagueEntityType.Team,
                    solo.UserId!.Value,
                    solo.DisplayName,
                    solo.TotalScore,
                    rank++,
                    [solo.UserId.Value],
                    IsSoloEntity: true));
            }
        }
        else
        {
            var rankedPlayers = state.PlayersBySessionId.Values
                .Where(p => p.UserId.HasValue)
                .OrderByDescending(p => p.TotalScore)
                .ThenBy(p => p.DisplayName, StringComparer.Ordinal)
                .ToList();

            int rank = 1;
            foreach (RoomPlayerState p in rankedPlayers)
            {
                entries.Add(new LeagueMatchResultEntryProjection(
                    LeagueEntityType.Player,
                    p.UserId!.Value,
                    p.DisplayName,
                    p.TotalScore,
                    rank++,
                    [p.UserId.Value],
                    IsSoloEntity: true));
            }
        }

        return entries.Count == 0
            ? null
            : new RoomRelationalProjection(
                LeagueMatchResults: new LeagueMatchResultsProjection(
                    leagueId,
                    state.CountsTowardStandings,
                    state.MatchSettings.CompetitionFormat,
                    entries));
    }
}

/// <summary>
/// [Layer 0] Idempotent snapshot of final League match results emitted with <see cref="GameFinishedEvent"/>.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record LeagueMatchResultEntryProjection(
    LeagueEntityType EntityType,
    Guid EntityId,
    string EntityName,
    int FinalPoints,
    int FinalRank,
    IReadOnlyList<Guid> ParticipantUserIds,
    bool IsSoloEntity);

[EngineLayer(EngineTier.Kernel)]
public sealed record LeagueMatchResultsProjection(
    Guid LeagueId,
    bool CountsTowardStandings,
    CompetitionFormat CompetitionFormat,
    IReadOnlyList<LeagueMatchResultEntryProjection> Entries);

/// <summary>
/// [Layer 0] Snapshot of updated total rounds and sequential round plans emitted when rounds are added or removed.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record RoundPlansSyncProjection(
    int TotalRounds,
    IReadOnlyList<RoomRoundPlanSpec> Plans);

/// <summary>
/// [Layer 0] Snapshot of finalized per-round/song scores emitted with <see cref="RoundCompletedEvent"/> or queue shrink.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record RoundCompletionProjection(
    Guid RoundId,
    RoomStatus NextRoomStatus,
    int GameRoundNumber,
    int SongNumber,
    bool PersistRoundSummaryScores,
    IReadOnlyList<PlayerScoreSnapshotRecord> PlayerScores);

/// <summary>
/// [Layer 0] Snapshot of recalculated scores emitted with <see cref="ScoreAdjustedEvent"/>.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record ScoreAdjustmentProjection(
    bool UpdateActiveRoundScore,
    IReadOnlyList<PlayerScoreSnapshotRecord> AllPlayerScores);

/// <summary>
/// [Layer 0] Snapshot of remaining round/total scores emitted with <see cref="PlayerKickedEvent"/>.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record PlayerKickProjection(
    string TargetPlayerSessionId,
    IReadOnlyList<int> RecomputedGameRounds,
    IReadOnlyList<(int GameRoundNumber, PlayerScoreSnapshotRecord Snapshot)> RemainingRoundSnapshots,
    IReadOnlyList<(string PlayerSessionId, int TotalScore)> RemainingTotalScores);
