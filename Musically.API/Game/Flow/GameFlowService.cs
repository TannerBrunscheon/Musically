using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Queue;
using Musically.API.Hubs;
using Musically.API.Music;
using Musically.API.Persistence.RoomState;
using Musically.API.Persistence.Shared;
using Musically.API.Security;

namespace Musically.API.Game.Flow;

/// <summary>
/// Owns round/song progression, scoreboard reveal coordination, and song-to-summary transitions.
/// </summary>
public sealed class GameFlowService(
    RoomRegistry registry,
    RoomBroadcaster broadcaster,
    IRoundStore roundStore,
    TimeProvider timeProvider,
    IMusicProviderRegistry? providerRegistry = null)
{
    public Task StartNextRoundAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(hostToken))
        {
            throw new InvalidOperationException("Host token is required.");
        }

        return StartNextRoundCoreAsync(roomCode, hostUserId, hostToken, allowAutoAdvance: false, cancellationToken);
    }

    public Task StartNextSongAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        CancellationToken cancellationToken = default) =>
        StartNextRoundAsync(roomCode, hostUserId, hostToken, cancellationToken);

    internal Task StartNextRoundAutoAdvanceAsync(
        string roomCode,
        Guid hostUserId,
        CancellationToken cancellationToken = default) =>
        StartNextRoundCoreAsync(roomCode, hostUserId, hostToken: null, allowAutoAdvance: true, cancellationToken);

    public async Task CompleteScoreboardRevealAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        CancellationToken cancellationToken = default)
    {
        RoomRuntimeState state = registry.RequireRoom(roomCode);
        DateTimeOffset now = timeProvider.GetUtcNow();
        await using (RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken))
        {
            HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);
            GameFlowDecisions.DecideCompleteScoreboardReveal(state, hostUserId, hostToken, now);
            roomLock.Release(); // Hot-path invariant: release per-room lock before broadcasting reveal completion.
        }

        await broadcaster.Room(state.RoomCode).ScoreboardRevealCompleted();
    }

    public async Task NotifyStageRevealCompletedAsync(
        string roomCode,
        string displayToken,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(displayToken))
        {
            throw new InvalidOperationException("Invalid or revoked stage display link.");
        }

        RoomRuntimeState state = registry.RequireRoom(roomCode);
        DateTimeOffset now = timeProvider.GetUtcNow();
        bool shouldBroadcast;
        await using (RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken))
        {
            shouldBroadcast = GameFlowDecisions.DecideNotifyStageRevealCompleted(state, displayToken, now);
            roomLock.Release(); // Hot-path invariant: release per-room lock before SignalR broadcast.
        }

        if (shouldBroadcast)
        {
            await broadcaster.Room(state.RoomCode).ScoreboardRevealCompleted();
        }
    }

    public async Task<RoomScoreboardsDto> GetRoomScoreboardsAsync(
        string roomCode,
        CancellationToken cancellationToken = default)
    {
        RoomRuntimeState state = registry.RequireRoom(roomCode);
        await using RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken);
        return GameFlowDecisions.BuildRoomScoreboards(state);
    }

    internal async Task DispatchEndRoundTickAsync(
        string roomCode,
        DateTimeOffset nowUtc,
        EndRoundTickAction end,
        CancellationToken cancellationToken)
    {
        CompleteRoundPersistenceOptions persistenceOptions = new(
            end.Summary.Status,
            end.Summary.GameRoundNumber,
            end.Summary.SongNumber,
            PersistRoundSummaryScores: end.Summary.SummaryKind is SummaryKind.Round or SummaryKind.Game,
            PlayerScores: end.PlayerSnapshots);

        await roundStore.CompleteRoundAsync(roomCode, end.RoundId, nowUtc, persistenceOptions, cancellationToken);

        IGameClient clients = broadcaster.Room(roomCode);
        IReadOnlyList<PlayerSummaryDto> broadcastTop15 = end.RoundLeaderboardTop15 ?? end.Summary.PrimaryTop;
        await clients.RoundEnded(end.RoundId, end.CleanTitle, end.ArtistName, end.AlbumArtUrl, broadcastTop15);
        await clients.StageSummaryUpdated(end.Summary);
        if (end.IsGameFinished)
        {
            await clients.GameEnded(end.TotalRounds, broadcastTop15);
        }

        if (registry.Rooms.TryGetValue(roomCode, out RoomRuntimeState? state))
        {
            RoomQueueDto? updatedQueue = null;
            await using (RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken))
            {
                if (state.RoundPlans.Count > 0)
                {
                    updatedQueue = QueueValidationHelpers.BuildRoomQueueUnderLock(state);
                }
                roomLock.Release(); // Hot-path invariant: release per-room lock before broadcasting updated host queue.
            }

            if (updatedQueue is not null)
            {
                await broadcaster.Host(roomCode).RoomQueueUpdated(updatedQueue);
            }
        }
    }

    private async Task StartNextRoundCoreAsync(
        string roomCode,
        Guid hostUserId,
        string? hostToken,
        bool allowAutoAdvance,
        CancellationToken cancellationToken)
    {
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);

        registry.Rooms.TryGetValue(normalizedCode, out RoomRuntimeState? state);
        StartRoundPreparation prep = new(
            NextRoundNumber: 1,
            NextGameRoundNumber: 1,
            NextSongNumber: 1,
            ProviderType: "local",
            AllowedTrackIds: null,
            PreferredTrackId: null);

        if (state is not null)
        {
            await using RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken);
            prep = GameFlowDecisions.PrepareStartNextRound(state, hostUserId, hostToken, allowAutoAdvance);
            roomLock.Release(); // Hot-path invariant: release per-room lock before DB round start & provider playback resolution.
        }

        StartedRoundRecord started;
        SelectedTrack resolvedTrack;
        try
        {
            started = await StartPersistedRoundAsync(
                normalizedCode,
                hostUserId,
                hostToken,
                allowAutoAdvance,
                prep,
                cancellationToken);
            resolvedTrack = await ResolvePlaybackTrackAsync(started.Track);
        }
        catch
        {
            if (state is not null)
            {
                await using RoomLockHandle resetLock = await state.AcquireLockAsync(CancellationToken.None);
                state.IsStartingRound = false;
            }

            throw;
        }

        RoomRoundConfig roundConfig = BuildRoundConfig(started, resolvedTrack, prep);

        state ??= registry.Rooms.GetOrAdd(
            normalizedCode,
            code => new RoomRuntimeState(
                code,
                hostUserId,
                "Host",
                string.IsNullOrWhiteSpace(hostToken) ? string.Empty : SecurityGuards.HashHostToken(hostToken),
                started.TotalRounds));

        HostActiveSongDto? hostActiveSong;
        RoomQueueDto? updatedQueue = null;
        await using (RoomLockHandle commitLock = await state.AcquireLockAsync(CancellationToken.None))
        {
            if (state.HostUserId == Guid.Empty)
            {
                state.HostUserId = hostUserId;
                if (!string.IsNullOrWhiteSpace(hostToken))
                {
                    state.HostTokenHash = SecurityGuards.HashHostToken(hostToken);
                }
            }

            state.IsStartingRound = false;
            state.TrackMetadataById[resolvedTrack.TrackId] = resolvedTrack;
            RoomRoundPlanState? startedPlan = state.GetRoundPlan(roundConfig.GameRoundNumber);
            if (startedPlan is not null &&
                startedPlan.QueuedTrackIds.Count >= roundConfig.SongNumber &&
                roundConfig.SongNumber >= 1 &&
                startedPlan.QueuedTrackIds[roundConfig.SongNumber - 1] != resolvedTrack.TrackId)
            {
                startedPlan.QueuedTrackIds[roundConfig.SongNumber - 1] = resolvedTrack.TrackId;
            }

            state.BeginBufferingRound(roundConfig);
            state.LastHostHeartbeatUtc = timeProvider.GetUtcNow();
            hostActiveSong = state.BuildHostActiveSong();
            if (state.RoundPlans.Count > 0)
            {
                updatedQueue = QueueValidationHelpers.BuildRoomQueueUnderLock(state);
            }

            commitLock.Release(); // Hot-path invariant: release per-room lock before LoadTrack / host broadcasts.
        }

        IGameClient hostClient = broadcaster.Host(normalizedCode);
        await hostClient.LoadTrack(
            roundConfig.RoundId,
            roundConfig.ProviderType,
            roundConfig.PlaybackUri,
            roundConfig.StartOffsetMs,
            roundConfig.DurationMs);
        if (hostActiveSong is not null)
        {
            await hostClient.HostSongMetadataUpdated(hostActiveSong);
        }
        if (updatedQueue is not null)
        {
            await hostClient.RoomQueueUpdated(updatedQueue);
        }
    }

    private Task<StartedRoundRecord> StartPersistedRoundAsync(
        string roomCode,
        Guid hostUserId,
        string? hostToken,
        bool allowAutoAdvance,
        StartRoundPreparation prep,
        CancellationToken cancellationToken) =>
        allowAutoAdvance
            ? roundStore.StartRoundForAutoAdvanceAsync(
                roomCode,
                hostUserId,
                prep.NextRoundNumber,
                prep.NextGameRoundNumber,
                prep.NextSongNumber,
                maskedInitial: string.Empty,
                prep.ProviderType,
                prep.AllowedTrackIds,
                prep.PreferredTrackId,
                cancellationToken)
            : roundStore.StartRoundAsync(
                roomCode,
                hostUserId,
                hostToken!,
                prep.NextRoundNumber,
                prep.NextGameRoundNumber,
                prep.NextSongNumber,
                maskedInitial: string.Empty,
                prep.ProviderType,
                prep.AllowedTrackIds,
                prep.PreferredTrackId,
                cancellationToken);

    private async Task<SelectedTrack> ResolvePlaybackTrackAsync(SelectedTrack track)
    {
        if (providerRegistry is not null &&
            providerRegistry.TryGetProvider(track.ProviderType, out IMusicProvider? activeProvider))
        {
            ResolvePlaybackOutcome playbackOutcome = await activeProvider.ResolvePlaybackAsync(
                track,
                CancellationToken.None);

            return playbackOutcome switch
            {
                PlaybackResolutionSuccess success => track with
                {
                    ProviderType = success.Playback.ProviderType,
                    PlaybackUri = success.Playback.PlaybackUri,
                    StartOffsetMs = success.Playback.StartOffsetMs,
                    DurationMs = success.Playback.DurationMs
                },
                PlaybackUnavailable unavailable => throw new InvalidOperationException(unavailable.Reason)
            };
        }

        return track;
    }

    private static RoomRoundConfig BuildRoundConfig(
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
