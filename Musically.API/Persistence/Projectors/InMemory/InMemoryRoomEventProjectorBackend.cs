using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Game.Events;
using Musically.API.Persistence.Projectors;
using Musically.API.Persistence.Shared;

namespace Musically.API.Persistence.Projectors.InMemory;

internal sealed class InMemoryRoomEventProjectorBackend(InMemoryRoomDatabase database) : IRoomEventProjectorBackend
{
    public Task ProjectStartedRoundAsync(
        RoomEventEnvelope envelope,
        RoundStartedEvent evt,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(envelope.RoomCode);
        if (!database.Rooms.TryGetValue(normalizedCode, out InMemoryRoomEntry? room))
        {
            return Task.CompletedTask;
        }

        lock (room)
        {
            if (!room.UsedTrackIds.Contains(evt.Track.TrackId))
            {
                room.UsedTrackIds.Add(evt.Track.TrackId);
            }

            room.CurrentRoundNumber = evt.RoundNumber;
            room.CurrentGameRoundNumber = evt.GameRoundNumber;
            room.CurrentSongNumber = evt.SongNumber;
            room.Status = RoomStatus.Buffering;
            room.HeartbeatUtc = envelope.OccurredAtUtc;
        }

        return Task.CompletedTask;
    }

    public Task ProjectPartSolvedBatchAsync(
        IReadOnlyList<ProjectedRoomEventItem> solves,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        foreach (ProjectedRoomEventItem item in solves)
        {
            PartSolvedEvent ps = (PartSolvedEvent)item.Envelope.Payload.Value!;
            string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(item.Envelope.RoomCode);
            string normalizedSid = RoomInputGuards.ValidatePlayerSessionIdOrThrow(ps.PlayerSessionId);
            if (!database.Rooms.TryGetValue(normalizedCode, out InMemoryRoomEntry? room))
            {
                continue;
            }

            room.PlayerConnections[normalizedSid] = true;
            InMemoryPlayerEntry player = room.Players.GetOrAdd(normalizedSid, _ => new InMemoryPlayerEntry
            {
                UserId = ps.UserId,
                DisplayName = string.IsNullOrWhiteSpace(ps.DisplayName) ? "Player" : ps.DisplayName.Trim()
            });

            if (ps.UserId.HasValue && !player.UserId.HasValue)
            {
                player.UserId = ps.UserId;
            }

            player.TotalScore = item.Projection?.AuthoritativeTotalScore ?? (player.TotalScore + ps.PointsAwarded);
        }

        return Task.CompletedTask;
    }

    public Task ProjectHostTokenRecoveredAsync(
        string roomCode,
        string newHostTokenHash,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        database.UpdateHostTokenHash(roomCode, newHostTokenHash);
        return Task.CompletedTask;
    }

    public Task ProjectRoomStatusAsync(
        string roomCode,
        RoomStatus status,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        database.SetRoomStatus(roomCode, status);
        return Task.CompletedTask;
    }

    public Task ProjectPlayerJoinedAsync(
        string roomCode,
        PlayerJoinedEvent evt,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        string sid = RoomInputGuards.ValidatePlayerSessionIdOrThrow(evt.PlayerSessionId);
        if (database.Rooms.TryGetValue(normalizedCode, out InMemoryRoomEntry? room))
        {
            room.PlayerConnections[sid] = true;
            if (room.Players.TryGetValue(sid, out InMemoryPlayerEntry? player))
            {
                player.DisplayName = string.IsNullOrWhiteSpace(evt.DisplayName) ? "Player" : evt.DisplayName.Trim();
                if (evt.UserId.HasValue && !player.UserId.HasValue)
                {
                    player.UserId = evt.UserId;
                }
            }
        }

        return Task.CompletedTask;
    }

    public Task ProjectPlayerClaimedAsync(
        string roomCode,
        PlayerClaimedEvent evt,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        string sid = RoomInputGuards.ValidatePlayerSessionIdOrThrow(evt.PlayerSessionId);
        if (database.Rooms.TryGetValue(normalizedCode, out InMemoryRoomEntry? room) &&
            room.Players.TryGetValue(sid, out InMemoryPlayerEntry? player) &&
            !player.UserId.HasValue)
        {
            player.UserId = evt.UserId;
        }

        return Task.CompletedTask;
    }
}
