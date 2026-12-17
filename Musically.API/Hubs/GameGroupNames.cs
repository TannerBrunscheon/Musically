using Musically.API.Game;

namespace Musically.API.Hubs;

/// <summary>
/// Helpers for deterministic SignalR group names. Domain rules live in <see cref="RoomDomainRules"/>.
/// </summary>
public static class GameGroupNames
{
    public static string HostGroup(string roomCode) => $"room:{NormalizeRoomCode(roomCode)}:host";

    public static string DisplayGroup(string roomCode) => $"room:{NormalizeRoomCode(roomCode)}:display";

    public static string PlayersGroup(string roomCode) => $"room:{NormalizeRoomCode(roomCode)}:players";

    public static string NormalizeRoomCode(string? roomCode) => RoomDomainRules.NormalizeRoomCode(roomCode);
}
