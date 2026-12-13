using Microsoft.Extensions.Logging.Abstractions;
using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Persistence.RoomState;

namespace Musically.API.Game.Recovery;

/// <summary>
/// Periodic heartbeat publisher and abandoned-room crash recovery reconstructor.
/// </summary>
public sealed class RoomRecoveryService(
    RoomRegistry registry,
    RoomBroadcaster broadcaster,
    IRoomLifecycleStore roomLifecycle,
    IRoomRecoveryStore roomRecovery,
    TimeProvider timeProvider,
    ILogger<RoomRecoveryService>? logger = null)
{
    private static readonly TimeSpan AbandonedRoomThreshold = TimeSpan.FromSeconds(5);

    private readonly ILogger<RoomRecoveryService> _logger = logger ?? NullLogger<RoomRecoveryService>.Instance;
    private int _hasCompletedStartupRecovery;

    public async Task ProcessHeartbeatAndRecoveryAsync(CancellationToken cancellationToken = default)
    {
        List<string> activeRoomCodes = [];
        foreach (RoomRuntimeState state in registry.Rooms.Values)
        {
            if (state.RequiresHeartbeatPersistence)
            {
                activeRoomCodes.Add(state.RoomCode);
            }
        }

        if (activeRoomCodes.Count > 0)
        {
            await roomLifecycle.UpdateHeartbeatsAsync(activeRoomCodes, registry.OwnerInstanceId, cancellationToken);
            DateTimeOffset now = timeProvider.GetUtcNow();
            foreach (string code in activeRoomCodes)
            {
                if (registry.Rooms.TryGetValue(code, out RoomRuntimeState? state))
                {
                    state.LastHeartbeatPersistedUtc = now;
                }
            }
        }

        bool isStartupSweep = Interlocked.Exchange(ref _hasCompletedStartupRecovery, 1) == 0;
        IReadOnlyList<RecoveredRoomRecord> claimed = await roomRecovery.ClaimAbandonedActiveRoomsAsync(
            registry.OwnerInstanceId,
            AbandonedRoomThreshold,
            includeOwnedOnStartup: isStartupSweep,
            cancellationToken);

        foreach (RecoveredRoomRecord recovered in claimed)
        {
            await ReconstructRecoveredRoomAsync(recovered, cancellationToken);
        }
    }

    private async Task ReconstructRecoveredRoomAsync(
        RecoveredRoomRecord recovered,
        CancellationToken cancellationToken)
    {
        bool addedNew = false;
        RoomRuntimeState state = registry.Rooms.GetOrAdd(recovered.RoomCode, _ =>
        {
            addedNew = true;
            RoomRuntimeState created = new(
                recovered.RoomCode,
                recovered.HostUserId,
                recovered.HostName,
                recovered.HostTokenHash,
                recovered.TotalRounds,
                recovered.SongsPerRound,
                recovered.ScoringMode)
            {
                ProviderType = recovered.ProviderType,
                ExternalPlaylistId = recovered.ExternalPlaylistId,
                PlaylistTrackIds = recovered.PlaylistTrackIds,
                DisplayTokenHash = recovered.DisplayTokenHash,
                EndSongEarlyEnabled = recovered.EndSongEarlyEnabled,
                AutoAdvanceEnabled = recovered.AutoAdvanceEnabled,
                SummaryDurationMs = recovered.SummaryDurationMs,
                ScoreboardRevealIntervalMs = recovered.ScoreboardRevealIntervalMs,
                CurrentRoundNumber = recovered.CurrentRoundNumber,
                CurrentGameRoundNumber = recovered.CurrentGameRoundNumber,
                CurrentSongNumber = recovered.CurrentSongNumber
            };
            created.HydrateRecoveredStatus(recovered.Status);
            RoomRegistry.HydrateRoundPlansUnderLock(created, recovered.RoundPlans);
            return created;
        });

        List<CharRevealDto>? catchUpReveals = null;
        Guid roundId = Guid.Empty;
        DateTimeOffset now = timeProvider.GetUtcNow();

        await using (RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken))
        {
            // Skip if another caller or earlier recovery already hydrated CurrentRound cleanly.
            if (!addedNew && (state.CurrentRound is not null || recovered.CurrentRound is null))
            {
                return;
            }

            ApplyRoomMetadataUnderLock(state, recovered);
            RestorePlayersAndBlocklistUnderLock(state, recovered);

            if (recovered.CurrentRound is not null)
            {
                roundId = recovered.CurrentRound.RoundId;
                catchUpReveals = RestoreCurrentRoundUnderLock(state, recovered, recovered.CurrentRound, now);
            }

            roomLock.Release(); // Hot-path invariant: release per-room lock before logging and catch-up broadcasts.
        }

        _logger.LogInformation(
            "Recovered abandoned room {RoomCode} (status={Status}, round={RoundNumber}) onto instance {InstanceId}.",
            recovered.RoomCode,
            recovered.Status,
            recovered.CurrentRoundNumber,
            registry.OwnerInstanceId);

        if (catchUpReveals is { Count: > 0 } && roundId != Guid.Empty)
        {
            await broadcaster.BroadcastRevealChunksAsync(recovered.RoomCode, roundId, catchUpReveals);
        }
    }

    private static void ApplyRoomMetadataUnderLock(RoomRuntimeState state, RecoveredRoomRecord recovered)
    {
        state.HostUserId = recovered.HostUserId;
        state.HostTokenHash = recovered.HostTokenHash;
        state.DisplayTokenHash ??= recovered.DisplayTokenHash;
        state.SongsPerRound = Math.Max(1, recovered.SongsPerRound);
        state.ScoringMode = recovered.ScoringMode;
        state.EndSongEarlyEnabled = recovered.EndSongEarlyEnabled;
        state.AutoAdvanceEnabled = recovered.AutoAdvanceEnabled;
        state.SummaryDurationMs = recovered.SummaryDurationMs;
        state.ScoreboardRevealIntervalMs = recovered.ScoreboardRevealIntervalMs;
        state.ProviderType = string.IsNullOrWhiteSpace(recovered.ProviderType) ? state.ProviderType : recovered.ProviderType;
        state.ExternalPlaylistId ??= recovered.ExternalPlaylistId;
        state.PlaylistTrackIds ??= recovered.PlaylistTrackIds;
        state.HydrateRecoveredStatus(recovered.Status);
        state.CurrentRoundNumber = recovered.CurrentRoundNumber;
        state.CurrentGameRoundNumber = recovered.CurrentGameRoundNumber;
        state.CurrentSongNumber = recovered.CurrentSongNumber;
        RoomRegistry.HydrateRoundPlansUnderLock(state, recovered.RoundPlans);
        RoomRegistry.SyncRoundPlanProgressFromRecoveryUnderLock(state);
    }

    private static void RestorePlayersAndBlocklistUnderLock(RoomRuntimeState state, RecoveredRoomRecord recovered)
    {
        foreach (RecoveredRoomPlayer p in recovered.Players)
        {
            if (state.PlayersBySessionId.TryGetValue(p.PlayerSessionId, out RoomPlayerState? existingPlayer))
            {
                existingPlayer.UserId ??= p.UserId;
                existingPlayer.TotalScore = Math.Max(existingPlayer.TotalScore, p.TotalScore);
                existingPlayer.CurrentRoundScore = Math.Max(existingPlayer.CurrentRoundScore, p.CurrentRoundScore);
                existingPlayer.CurrentSongScore = Math.Max(existingPlayer.CurrentSongScore, p.CurrentSongScore);
                existingPlayer.LastSongPoints ??= p.LastSongPoints > 0 ? p.LastSongPoints : null;
            }
            else
            {
                state.PlayersBySessionId[p.PlayerSessionId] = new RoomPlayerState
                {
                    PlayerSessionId = p.PlayerSessionId,
                    PublicPlayerId = p.PublicPlayerId,
                    UserId = p.UserId,
                    DisplayName = p.DisplayName,
                    TotalScore = p.TotalScore,
                    CurrentRoundScore = p.CurrentRoundScore,
                    CurrentSongScore = p.CurrentSongScore,
                    LastSongPoints = p.LastSongPoints > 0 ? p.LastSongPoints : null,
                    LastRoundPoints = p.LastSongPoints > 0 ? p.LastSongPoints : null,
                    IsConnected = p.IsConnected,
                    LastSeenUtc = p.LastSeenUtc
                };
            }
        }

        if (recovered.RoundPlayerScores is { Count: > 0 })
        {
            foreach (RecoveredRoundPlayerScore rs in recovered.RoundPlayerScores)
            {
                if (state.PlayersBySessionId.TryGetValue(rs.PlayerSessionId, out RoomPlayerState? player))
                {
                    player.RoundScoresByRound[rs.GameRoundNumber] = rs.RoundScore;
                }
            }
        }

        if (recovered.KickedPlayers is { Count: > 0 })
        {
            foreach (RecoveredKickedPlayer kicked in recovered.KickedPlayers)
            {
                state.KickedSessionIds.Add(kicked.PlayerSessionId);
                if (kicked.UserId.HasValue)
                {
                    state.KickedUserIds.Add(kicked.UserId.Value);
                }
            }
        }
    }

    private static List<CharRevealDto>? RestoreCurrentRoundUnderLock(
        RoomRuntimeState state,
        RecoveredRoomRecord recovered,
        RecoveredRoundRecord round,
        DateTimeOffset now)
    {
        string cleanTitle = string.IsNullOrWhiteSpace(round.Track.CleanTitle)
            ? TitleSanitizer.Sanitize(round.Track.RawTitle)
            : round.Track.CleanTitle;

        CombinedRevealSchedule schedule = RevealScheduleBuilder.BuildCombined(
            cleanTitle,
            round.Track.ArtistName,
            round.Track.DurationMs,
            new Random(round.RevealSeed));

        int recoveredGameRound = round.GameRoundNumber > 0
            ? round.GameRoundNumber
            : (recovered.CurrentGameRoundNumber > 0 ? recovered.CurrentGameRoundNumber : round.RoundNumber);
        int recoveredSongNum = round.SongNumber > 0
            ? round.SongNumber
            : (recovered.CurrentSongNumber > 0 ? recovered.CurrentSongNumber : 1);

        RoomRoundConfig roundConfig = new(
            round.RoundId,
            round.RoundNumber,
            round.Track.TrackId,
            round.Track.ProviderType,
            round.Track.PlaybackUri,
            round.Track.RawTitle,
            cleanTitle,
            round.Track.ArtistName,
            round.Track.AlbumArtUrl,
            round.Track.StartOffsetMs,
            round.Track.DurationMs,
            round.RevealSeed,
            schedule.InitialTitleMask,
            schedule.InitialArtistMask,
            schedule,
            recoveredGameRound,
            recoveredSongNum);

        Dictionary<string, int> restoredRoundScores = state.PlayersBySessionId.ToDictionary(
            kv => kv.Key,
            kv => kv.Value.CurrentRoundScore,
            StringComparer.Ordinal);
        Dictionary<string, int> restoredSongScores = state.PlayersBySessionId.ToDictionary(
            kv => kv.Key,
            kv => kv.Value.CurrentSongScore,
            StringComparer.Ordinal);

        state.HydrateRecoveredRound(roundConfig, recovered.Status);
        foreach ((string sid, int roundScore) in restoredRoundScores)
        {
            if (state.PlayersBySessionId.TryGetValue(sid, out RoomPlayerState? restoredPlayer))
            {
                restoredPlayer.CurrentRoundScore = roundScore;
                restoredPlayer.CurrentSongScore = restoredSongScores.GetValueOrDefault(sid, 0);
                restoredPlayer.LastSongPoints = restoredPlayer.CurrentSongScore > 0 ? restoredPlayer.CurrentSongScore : null;
                restoredPlayer.LastRoundPoints = restoredPlayer.CurrentSongScore > 0 ? restoredPlayer.CurrentSongScore : null;
                if (state.ScoringMode == ScoringMode.Absolute && roundScore > 0)
                {
                    restoredPlayer.RoundScoresByRound[recoveredGameRound] = roundScore;
                }
            }
        }

        state.StartedAtUtc = round.StartedAtUtc;
        state.PausedAtUtc = round.PausedAtUtc;
        state.PausedDurationMs = Math.Max(0, round.PausedDurationMs);
        state.DriftAdjustmentMs = round.DriftAdjustmentMs;
        state.LastKnownAudioOffsetMs = Math.Max(0, round.LastKnownAudioOffsetMs);
        state.LastHostHeartbeatUtc = now;

        if (recovered.Status is RoomStatus.SongSummary or RoomStatus.RoundSummary)
        {
            state.RoundSummaryEnteredAtUtc = now;
            state.RoundEndDispatched = true;
            SummaryKind kind = recovered.Status == RoomStatus.SongSummary ? SummaryKind.Song : SummaryKind.Round;
            (state.LastSummaryDetails, _) = state.BuildDualScoreboards(kind, recovered.Status, roundConfig);
        }

        if (recovered.Status == RoomStatus.Playing && state.HostConnectionIds.Count == 0)
        {
            state.HostDisconnectedAtUtc = now;
        }

        ApplyRecoveredSolvesUnderLock(state, recovered.CurrentRoundSolves);

        int elapsedMs = state.ComputeEffectiveElapsedMs(now);
        IReadOnlyList<RevealStep> dueSteps = schedule.GetRevealedAtOrBefore(elapsedMs);
        List<CharRevealDto>? catchUpReveals = null;
        foreach (RevealStep step in dueSteps)
        {
            if (state.TryApplyReveal(step.Target, step.Index, step.Char))
            {
                catchUpReveals ??= [];
                catchUpReveals.Add(new CharRevealDto(step.Index, step.Char, step.Target));
            }
        }

        return catchUpReveals;
    }

    private static void ApplyRecoveredSolvesUnderLock(
        RoomRuntimeState state,
        IReadOnlyList<RecoveredRoundSolve> solves)
    {
        int titleRank = 0;
        int artistRank = 0;
        Dictionary<string, int> solveSongSums = new(StringComparer.Ordinal);
        foreach (RecoveredRoundSolve solve in solves)
        {
            RevealTarget solveTarget = RevealTargetWire.FromWire(solve.SolveTarget);
            int rank = solveTarget == RevealTarget.Artist ? ++artistRank : ++titleRank;
            Dictionary<string, RoundSolveRecord> targetSolves = solveTarget == RevealTarget.Artist
                ? state.SolvedArtistPlayers
                : state.SolvedTitlePlayers;

            state.PlayersBySessionId.TryGetValue(solve.PlayerSessionId, out RoomPlayerState? player);
            Guid publicPlayerId = player?.PublicPlayerId ?? Guid.NewGuid();
            string displayName = player?.DisplayName ?? "Player";
            int totalScore = player?.TotalScore ?? solve.PointsAwarded;
            solveSongSums[solve.PlayerSessionId] = solveSongSums.GetValueOrDefault(solve.PlayerSessionId, 0) + solve.PointsAwarded;

            targetSolves[solve.PlayerSessionId] = new RoundSolveRecord(
                solve.PlayerSessionId,
                publicPlayerId,
                solve.UserId,
                displayName,
                solve.SolveTimeMs,
                solve.PointsAwarded,
                totalScore,
                rank,
                solve.CreatedAtUtc);
        }

        foreach ((string sid, int songSum) in solveSongSums)
        {
            if (state.PlayersBySessionId.TryGetValue(sid, out RoomPlayerState? player))
            {
                if (player.CurrentSongScore < songSum)
                {
                    player.CurrentSongScore = songSum;
                }
                if (player.CurrentRoundScore < player.CurrentSongScore)
                {
                    player.CurrentRoundScore = player.CurrentSongScore;
                }
                player.LastSongPoints = player.CurrentSongScore;
                player.LastRoundPoints = player.CurrentSongScore;
            }
        }
    }
}
