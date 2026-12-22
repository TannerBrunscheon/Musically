using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Persistence.Shared;

using Musically.API.Persistence.RoomState;

namespace Musically.API.Persistence.RoomState.InMemory;

public sealed class InMemoryRoomLifecycleStore(InMemoryRoomDatabase database) : IRoomLifecycleStore
{
    public Task<RoomStatus?> GetRoomStatusAsync(
        string roomCode,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        if (!database.Rooms.TryGetValue(normalizedCode, out InMemoryRoomEntry? room))
        {
            return Task.FromResult<RoomStatus?>(null);
        }

        lock (room)
        {
            return Task.FromResult<RoomStatus?>(room.Status);
        }
    }

    public Task<IReadOnlyList<string>> GetOpenRoomCodesByHostAsync(
        Guid hostUserId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (hostUserId == Guid.Empty)
        {
            return Task.FromResult<IReadOnlyList<string>>([]);
        }

        List<(string Code, DateTimeOffset Heartbeat)> matches = [];
        foreach (InMemoryRoomEntry room in database.Rooms.Values)
        {
            lock (room)
            {
                if (room.HostUserId == hostUserId && room.Status != RoomStatus.Finished)
                {
                    matches.Add((room.RoomCode, room.HeartbeatUtc));
                }
            }
        }

        IReadOnlyList<string> ordered = matches
            .OrderByDescending(m => m.Heartbeat)
            .ThenBy(m => m.Code, StringComparer.Ordinal)
            .Select(m => m.Code)
            .ToArray();
        return Task.FromResult(ordered);
    }

    public Task FinishRoomAsync(
        string roomCode,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        database.SetRoomStatus(roomCode, RoomStatus.Finished);
        return Task.CompletedTask;
    }

    public Task UpdateHeartbeatAsync(
        string roomCode,
        string ownerInstanceId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerInstanceId);
        if (database.Rooms.TryGetValue(normalizedCode, out InMemoryRoomEntry? room))
        {
            lock (room)
            {
                room.OwnerInstanceId = ownerInstanceId.Trim();
                room.HeartbeatUtc = DateTimeOffset.UtcNow;
            }
        }

        return Task.CompletedTask;
    }

    public Task UpdateHeartbeatsAsync(
        IReadOnlyCollection<string> roomCodes,
        string ownerInstanceId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(roomCodes);
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerInstanceId);
        cancellationToken.ThrowIfCancellationRequested();

        string trimmedOwner = ownerInstanceId.Trim();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        foreach (string roomCode in roomCodes)
        {
            string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
            if (database.Rooms.TryGetValue(normalizedCode, out InMemoryRoomEntry? room))
            {
                lock (room)
                {
                    room.OwnerInstanceId = trimmedOwner;
                    room.HeartbeatUtc = now;
                }
            }
        }

        return Task.CompletedTask;
    }

    public Task UpdateDisplayTokenHashAsync(
        string roomCode,
        string displayTokenHash,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        if (database.Rooms.TryGetValue(normalizedCode, out InMemoryRoomEntry? room))
        {
            lock (room)
            {
                room.DisplayTokenHash = displayTokenHash;
                room.HeartbeatUtc = DateTimeOffset.UtcNow;
            }
        }

        return Task.CompletedTask;
    }

    public Task UpdateRoomOptionsAsync(
        RoomOptionsPersistenceRequest options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        cancellationToken.ThrowIfCancellationRequested();
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(options.RoomCode);
        if (database.Rooms.TryGetValue(normalizedCode, out InMemoryRoomEntry? room))
        {
            lock (room)
            {
                room.ScoringMode = options.ScoringMode;
                room.EndSongEarlyEnabled = options.EndSongEarlyEnabled;
                room.AutoAdvanceEnabled = options.AutoAdvanceEnabled;
                room.SummaryDurationMs = RoomOptionsNormalizer.ClampSummaryDurationMs(options.SummaryDurationMs);
                room.ScoreboardRevealIntervalMs = ScoreCalculator.ValidateRevealStepIntervalMs(options.ScoreboardRevealIntervalMs);
                room.HeartbeatUtc = DateTimeOffset.UtcNow;
            }
        }

        return Task.CompletedTask;
    }
}
