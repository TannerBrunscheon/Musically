using Musically.API.Game;
using Musically.API.Contracts;
using Musically.API.Hubs;
using Musically.API.Persistence.Shared;
using Musically.API.Security;

using Musically.API.Persistence.Rooms;

namespace Musically.API.Persistence.Rooms.InMemory;

public sealed class InMemoryRoomMembershipStore(InMemoryRoomDatabase database) : IRoomMembershipStore
{
    public Task<(RoomSyncSnapshotDto Snapshot, RoomMusicSourceMetadata MusicSource)> JoinRoomAsHostWithMetadataAsync(
        string roomCode,
        string hostToken,
        Guid callerUserId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string normalized = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        if (!database.Rooms.TryGetValue(normalized, out InMemoryRoomEntry? room) ||
            room.HostUserId != callerUserId ||
            !SecurityGuards.VerifyHostToken(hostToken, room.HostTokenHash))
        {
            throw new InvalidOperationException("Invalid host credentials for this room.");
        }

        lock (room)
        {
            return Task.FromResult((
                InMemoryRoomSnapshotHelper.BuildSnapshot(room, 0),
                InMemoryRoomSnapshotHelper.ToMusicSource(room)));
        }
    }

    public Task<(CreateRoomResultDto Credentials, RoomSyncSnapshotDto Snapshot, RoomMusicSourceMetadata MusicSource)> RecoverHostTokenWithMetadataAsync(
        string roomCode,
        Guid callerUserId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string normalized = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        if (!database.Rooms.TryGetValue(normalized, out InMemoryRoomEntry? room) || room.HostUserId != callerUserId)
        {
            throw new InvalidOperationException("Room not found or caller is not the room host.");
        }

        lock (room)
        {
            string newToken = SecurityGuards.GenerateHostToken();
            room.HostTokenHash = SecurityGuards.HashHostToken(newToken);
            return Task.FromResult((
                new CreateRoomResultDto(room.RoomCode, newToken),
                InMemoryRoomSnapshotHelper.BuildSnapshot(room, 0),
                InMemoryRoomSnapshotHelper.ToMusicSource(room)));
        }
    }

    public Task<PlayerJoinResult> JoinRoomAsPlayerAsync(
        string roomCode,
        string playerSessionId,
        Guid? userId,
        string displayName,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string normalized = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        string normalizedSessionId = RoomInputGuards.ValidatePlayerSessionIdOrThrow(playerSessionId);

        if (!database.Rooms.TryGetValue(normalized, out InMemoryRoomEntry? room))
        {
            throw new InvalidOperationException($"Room '{normalized}' was not found.");
        }

        string sanitizedName = RoomInputGuards.NormalizeDisplayName(displayName, "Player");
        lock (room)
        {
            if (room.KickedSessionIds.Contains(normalizedSessionId) ||
                (userId.HasValue && room.KickedUserIds.Contains(userId.Value)))
            {
                throw new InvalidOperationException("Removed from room");
            }

            bool takenByOther = room.Players.Any(kv =>
                !string.Equals(kv.Key, normalizedSessionId, StringComparison.Ordinal) &&
                string.Equals(kv.Value.DisplayName, sanitizedName, StringComparison.OrdinalIgnoreCase));
            if (takenByOther)
            {
                throw new InvalidOperationException($"Username '{sanitizedName}' is already taken in this room.");
            }

            InMemoryPlayerEntry player = room.Players.AddOrUpdate(
                normalizedSessionId,
                _ => new InMemoryPlayerEntry { DisplayName = sanitizedName, UserId = userId },
                (_, existing) =>
                {
                    existing.DisplayName = sanitizedName;
                    existing.UserId ??= userId;
                    return existing;
                });

            room.PlayerConnections[normalizedSessionId] = true;

            IReadOnlyList<PlayerSummaryDto> topPlayers = GameGroupNames.CapTopPlayers(
                room.Players.Values.Select(p =>
                    new PlayerSummaryDto(p.PublicPlayerId, p.DisplayName, p.TotalScore, null, p.UserId.HasValue)));

            RoomSyncSnapshotDto snapshot = InMemoryRoomSnapshotHelper.BuildSnapshot(room, player.TotalScore, topPlayers);
            return Task.FromResult(new PlayerJoinResult(
                snapshot,
                room.Players.Count,
                topPlayers,
                player.PublicPlayerId,
                InMemoryRoomSnapshotHelper.ToMusicSource(room)));
        }
    }

    public Task<(RoomSyncSnapshotDto Snapshot, RoomMusicSourceMetadata MusicSource)> JoinRoomAsDisplayWithMetadataAsync(
        string roomCode,
        string displayToken,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string normalized = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        if (!database.Rooms.TryGetValue(normalized, out InMemoryRoomEntry? room))
        {
            throw new InvalidOperationException($"Room '{normalized}' was not found.");
        }

        lock (room)
        {
            if (!SecurityGuards.VerifyHostToken(displayToken, room.DisplayTokenHash))
            {
                throw new InvalidOperationException("Invalid or revoked stage display link.");
            }

            return Task.FromResult((
                InMemoryRoomSnapshotHelper.BuildSnapshot(room, 0),
                InMemoryRoomSnapshotHelper.ToMusicSource(room)));
        }
    }
}
