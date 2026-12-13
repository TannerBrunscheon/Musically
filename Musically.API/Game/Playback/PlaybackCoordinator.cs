using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Flow;
using Musically.API.Hubs;
using Musically.API.Persistence.RoomState;

namespace Musically.API.Game.Playback;

/// <summary>
/// Manages host playback lifecycle controls (confirm start, pause, resume, drift sync, skip song).
/// </summary>
public sealed class PlaybackCoordinator(
    RoomRegistry registry,
    RoomBroadcaster broadcaster,
    GameFlowService flowService,
    IPlaybackStateStore playbackState,
    TimeProvider timeProvider)
{
    public async Task ConfirmPlaybackStartedAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        Guid roundId,
        CancellationToken cancellationToken = default)
    {
        RoomRuntimeState state = registry.RequireRoom(roomCode);
        DateTimeOffset now = timeProvider.GetUtcNow();
        ConfirmPlaybackDispatch dispatch;

        await using (RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken))
        {
            dispatch = PlaybackDecisions.DecideConfirmPlaybackStarted(state, hostUserId, hostToken, roundId, now);
            roomLock.Release(); // Hot-path invariant: release per-room lock before DB mark and SignalR broadcasts.
        }

        await playbackState.MarkPlaybackStartedAsync(state.RoomCode, roundId, now, cancellationToken);

        IGameClient clients = broadcaster.Room(state.RoomCode);
        await clients.RoundStarted(
            roundId,
            dispatch.RoundNumber,
            dispatch.TotalRounds,
            dispatch.InitialTitleMask,
            dispatch.InitialArtistMask,
            dispatch.DurationMs);
        await clients.SongContextUpdated(dispatch.SongContext);
    }

    public async Task PausePlaybackAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        Guid roundId,
        CancellationToken cancellationToken = default)
    {
        RoomRuntimeState state = registry.RequireRoom(roomCode);
        DateTimeOffset now = timeProvider.GetUtcNow();
        PausePlaybackDispatch dispatch;

        await using (RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken))
        {
            dispatch = PlaybackDecisions.DecidePausePlayback(state, hostUserId, hostToken, roundId, now);
            roomLock.Release(); // Hot-path invariant: release per-room lock before DB pause persistence and broadcast.
        }

        await DispatchPauseTickAsync(
            state.RoomCode,
            roundId,
            dispatch.LastKnownOffsetMs,
            dispatch.ElapsedMs,
            now,
            cancellationToken);
    }

    public async Task SkipCurrentSongAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        Guid roundId,
        CancellationToken cancellationToken = default)
    {
        RoomRuntimeState state = registry.RequireRoom(roomCode);
        DateTimeOffset now = timeProvider.GetUtcNow();
        EndRoundTickAction endAction;

        await using (RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken))
        {
            endAction = PlaybackDecisions.DecideSkipCurrentSong(state, hostUserId, hostToken, roundId, now);
            roomLock.Release(); // Hot-path invariant: release per-room lock before DB completion & broadcasts.
        }

        await flowService.DispatchEndRoundTickAsync(state.RoomCode, now, endAction, cancellationToken);
    }

    public async Task SyncPlaybackTimeAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        Guid roundId,
        int audioCurrentTimeMs,
        CancellationToken cancellationToken = default)
    {
        RoomRuntimeState state = registry.RequireRoom(roomCode);
        DateTimeOffset now = timeProvider.GetUtcNow();
        SyncPlaybackDispatch? dispatch;

        await using (RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken))
        {
            dispatch = PlaybackDecisions.DecideSyncPlaybackTime(
                state,
                hostUserId,
                hostToken,
                roundId,
                audioCurrentTimeMs,
                now);
            roomLock.Release(); // Hot-path invariant: release per-room lock before DB drift persistence.
        }

        if (dispatch is { DriftAdjusted: true })
        {
            await playbackState.UpdatePlaybackOffsetAsync(
                state.RoomCode,
                roundId,
                dispatch.DriftAdjustmentMs,
                dispatch.LastKnownAudioOffsetMs,
                cancellationToken);
        }
    }

    public async Task ResumePlaybackAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        Guid roundId,
        int audioCurrentTimeMs,
        CancellationToken cancellationToken = default)
    {
        RoomRuntimeState state = registry.RequireRoom(roomCode);
        DateTimeOffset now = timeProvider.GetUtcNow();
        ResumePlaybackDispatch dispatch;

        await using (RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken))
        {
            dispatch = PlaybackDecisions.DecideResumePlayback(
                state,
                hostUserId,
                hostToken,
                roundId,
                audioCurrentTimeMs,
                now);
            roomLock.Release(); // Hot-path invariant: release per-room lock before DB resume persistence and broadcast.
        }

        await playbackState.MarkRoundResumedAsync(
            state.RoomCode,
            roundId,
            dispatch.PausedDurationMs,
            dispatch.LastKnownAudioOffsetMs,
            cancellationToken);

        if (dispatch.DriftAdjusted)
        {
            await playbackState.UpdatePlaybackOffsetAsync(
                state.RoomCode,
                roundId,
                dispatch.DriftAdjustmentMs,
                dispatch.LastKnownAudioOffsetMs,
                cancellationToken);
        }

        await broadcaster.Room(state.RoomCode).RoundResumed(roundId, dispatch.ElapsedMs);
    }

    internal async Task DispatchPauseTickAsync(
        string roomCode,
        Guid roundId,
        int lastKnownOffsetMs,
        int elapsedMs,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        await playbackState.MarkRoundPausedAsync(
            roomCode,
            roundId,
            nowUtc,
            lastKnownOffsetMs,
            cancellationToken);

        await broadcaster.Room(roomCode).RoundPaused(roundId, elapsedMs);
    }
}
