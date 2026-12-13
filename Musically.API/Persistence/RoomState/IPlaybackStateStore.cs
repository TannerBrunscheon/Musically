namespace Musically.API.Persistence.RoomState;

public interface IPlaybackStateStore
{
    Task MarkPlaybackStartedAsync(
        string roomCode,
        Guid roundId,
        DateTimeOffset startedAtUtc,
        CancellationToken cancellationToken = default);

    Task MarkRoundPausedAsync(
        string roomCode,
        Guid roundId,
        DateTimeOffset pausedAtUtc,
        int lastKnownAudioOffsetMs = 0,
        CancellationToken cancellationToken = default);

    Task MarkRoundResumedAsync(
        string roomCode,
        Guid roundId,
        int pausedDurationMs,
        int lastKnownAudioOffsetMs,
        CancellationToken cancellationToken = default);

    Task UpdatePlaybackOffsetAsync(
        string roomCode,
        Guid roundId,
        int driftAdjustmentMs,
        int lastKnownAudioOffsetMs,
        CancellationToken cancellationToken = default);
}
