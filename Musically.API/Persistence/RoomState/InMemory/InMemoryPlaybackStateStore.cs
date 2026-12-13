using Musically.API.Contracts;
using Musically.API.Persistence.Shared;

using Musically.API.Persistence.RoomState;

namespace Musically.API.Persistence.RoomState.InMemory;

public sealed class InMemoryPlaybackStateStore(InMemoryRoomDatabase database) : IPlaybackStateStore
{
    public Task MarkPlaybackStartedAsync(
        string roomCode,
        Guid roundId,
        DateTimeOffset startedAtUtc,
        CancellationToken cancellationToken = default)
    {
        _ = roundId;
        _ = startedAtUtc;
        cancellationToken.ThrowIfCancellationRequested();
        database.SetRoomStatus(roomCode, RoomStatus.Playing);
        return Task.CompletedTask;
    }

    public Task MarkRoundPausedAsync(
        string roomCode,
        Guid roundId,
        DateTimeOffset pausedAtUtc,
        int lastKnownAudioOffsetMs = 0,
        CancellationToken cancellationToken = default)
    {
        _ = roundId;
        _ = pausedAtUtc;
        _ = lastKnownAudioOffsetMs;
        cancellationToken.ThrowIfCancellationRequested();
        database.SetRoomStatus(roomCode, RoomStatus.Paused);
        return Task.CompletedTask;
    }

    public Task MarkRoundResumedAsync(
        string roomCode,
        Guid roundId,
        int pausedDurationMs,
        int lastKnownAudioOffsetMs,
        CancellationToken cancellationToken = default)
    {
        _ = roundId;
        _ = pausedDurationMs;
        _ = lastKnownAudioOffsetMs;
        cancellationToken.ThrowIfCancellationRequested();
        database.SetRoomStatus(roomCode, RoomStatus.Playing);
        return Task.CompletedTask;
    }

    public Task UpdatePlaybackOffsetAsync(
        string roomCode,
        Guid roundId,
        int driftAdjustmentMs,
        int lastKnownAudioOffsetMs,
        CancellationToken cancellationToken = default)
    {
        _ = roundId;
        _ = driftAdjustmentMs;
        _ = lastKnownAudioOffsetMs;
        cancellationToken.ThrowIfCancellationRequested();
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        if (database.Rooms.TryGetValue(normalizedCode, out InMemoryRoomEntry? room))
        {
            lock (room)
            {
                room.HeartbeatUtc = DateTimeOffset.UtcNow;
            }
        }

        return Task.CompletedTask;
    }
}
