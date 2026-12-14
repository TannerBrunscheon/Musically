using Musically.API.Game;
using Musically.API.Persistence.Shared;

using Musically.API.Persistence.RoomState;

namespace Musically.API.Persistence.RoomState.InMemory;

public sealed class InMemoryModerationStore(InMemoryRoomDatabase database) : IModerationStore
{
    public Task PersistScoreAdjustmentAsync(
        ScoreAdjustmentPersistenceRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(request.RoomCode);
        if (database.Rooms.TryGetValue(normalizedCode, out InMemoryRoomEntry? room))
        {
            lock (room)
            {
                foreach (PlayerScoreSnapshotRecord snap in request.AllPlayerScores)
                {
                    if (room.Players.TryGetValue(snap.PlayerSessionId, out InMemoryPlayerEntry? player))
                    {
                        player.TotalScore = snap.TotalScore;
                    }
                }

                room.HeartbeatUtc = DateTimeOffset.UtcNow;
            }
        }

        return Task.CompletedTask;
    }

    public Task PersistPlayerKickAsync(
        KickPlayerPersistenceRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(request.RoomCode);
        if (database.Rooms.TryGetValue(normalizedCode, out InMemoryRoomEntry? room))
        {
            lock (room)
            {
                room.KickedSessionIds.Add(request.TargetPlayerSessionId);
                if (request.TargetUserId.HasValue)
                {
                    room.KickedUserIds.Add(request.TargetUserId.Value);
                }

                room.Players.TryRemove(request.TargetPlayerSessionId, out _);
                room.PlayerConnections.TryRemove(request.TargetPlayerSessionId, out _);

                foreach ((string sid, int totalScore) in request.RemainingTotalScores)
                {
                    if (room.Players.TryGetValue(sid, out InMemoryPlayerEntry? player))
                    {
                        player.TotalScore = totalScore;
                    }
                }

                room.HeartbeatUtc = DateTimeOffset.UtcNow;
            }
        }

        return Task.CompletedTask;
    }
}
