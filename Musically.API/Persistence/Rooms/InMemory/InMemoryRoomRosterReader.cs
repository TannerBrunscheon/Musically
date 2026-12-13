using Musically.API.Contracts;
using Musically.API.Persistence.Shared;
using Musically.API.Security;

using Musically.API.Persistence.Rooms;

namespace Musically.API.Persistence.Rooms.InMemory;

public sealed class InMemoryRoomRosterReader(InMemoryRoomDatabase database) : IRoomRosterReader
{
    public Task<RoomPlayersPageDto> GetRoomPlayersPageAsync(
        string roomCode,
        Guid callerUserId,
        int page = 1,
        int pageSize = 10,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string normalized = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        if (!database.Rooms.TryGetValue(normalized, out InMemoryRoomEntry? room) || room.HostUserId != callerUserId)
        {
            throw new InvalidOperationException("Room not found or caller is not the room host.");
        }

        return Task.FromResult(BuildSortedPage(room, page, pageSize));
    }

    public Task<RoomPlayersPageDto> GetDisplayPlayersPageAsync(
        string roomCode,
        string displayToken,
        int page = 1,
        int pageSize = 10,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string normalized = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        if (!database.Rooms.TryGetValue(normalized, out InMemoryRoomEntry? room))
        {
            throw new InvalidOperationException($"Room '{normalized}' was not found.");
        }

        if (!SecurityGuards.VerifyHostToken(displayToken, room.DisplayTokenHash))
        {
            throw new InvalidOperationException("Invalid or revoked stage display link.");
        }

        return Task.FromResult(BuildSortedPage(room, page, pageSize));
    }

    private static RoomPlayersPageDto BuildSortedPage(InMemoryRoomEntry room, int page, int pageSize)
    {
        lock (room)
        {
            IReadOnlyList<PlayerSummaryDto> ordered = room.Players
                .Where(kv => !room.PlayerConnections.TryGetValue(kv.Key, out bool connected) || connected)
                .Select(kv => kv.Value)
                .OrderByDescending(p => p.TotalScore)
                .ThenBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(p => p.PublicPlayerId)
                .Select(p => new PlayerSummaryDto(p.PublicPlayerId, p.DisplayName, p.TotalScore, null, p.UserId.HasValue))
                .ToArray();

            return RoomInputGuards.BuildPageFromSortedRoster(room.RoomCode, ordered, page, pageSize);
        }
    }
}
