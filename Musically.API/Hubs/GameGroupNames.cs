using Musically.API.Contracts;
using Musically.API.Game;

namespace Musically.API.Hubs;

/// <summary>
/// Helpers for deterministic SignalR group names and backwards-compatible domain room-code/roster delegates.
/// </summary>
public static class GameGroupNames
{
    public const int MaxLeaderboardEntries = RoomDomainRules.MaxLeaderboardEntries;
    public const int MaxSummaryPreviewEntries = RoomDomainRules.MaxSummaryPreviewEntries;
    public const int MaxSongsPerRound = RoomDomainRules.MaxSongsPerRound;

    public static string HostGroup(string roomCode) => $"room:{NormalizeRoomCode(roomCode)}:host";

    public static string DisplayGroup(string roomCode) => $"room:{NormalizeRoomCode(roomCode)}:display";

    public static string PlayersGroup(string roomCode) => $"room:{NormalizeRoomCode(roomCode)}:players";

    public static string NormalizeRoomCode(string? roomCode) => RoomDomainRules.NormalizeRoomCode(roomCode);

    public static bool IsValidRoomCode(string? roomCode) => RoomDomainRules.IsValidRoomCode(roomCode);

    public static int ClampTotalRounds(int totalRounds) => RoomDomainRules.ClampTotalRounds(totalRounds);

    public static int ClampSongsPerRound(int songsPerRound) => RoomDomainRules.ClampSongsPerRound(songsPerRound);

    public static string GenerateRoomCode(int length = 6) => RoomDomainRules.GenerateRoomCode(length);

    public static IReadOnlyList<PlayerSummaryDto> CapTopPlayers(IEnumerable<PlayerSummaryDto> players) =>
        RoomDomainRules.CapTopPlayers(players);
}
