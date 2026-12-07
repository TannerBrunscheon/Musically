using System.Security.Cryptography;
using Musically.API.Contracts;

namespace Musically.API.Hubs;

/// <summary>
/// Helpers for deterministic SignalR group names, room code validation/generation,
/// and Top-15 public roster capping (staying safely under PostgreSQL NOTIFY payload limits).
/// </summary>
public static class GameGroupNames
{
    public const int MaxLeaderboardEntries = 15;
    public const int MaxSummaryPreviewEntries = 8;
    public const int MaxSongsPerRound = 50;
    private const string RoomCodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    public static string HostGroup(string roomCode) => $"room:{NormalizeRoomCode(roomCode)}:host";

    public static string DisplayGroup(string roomCode) => $"room:{NormalizeRoomCode(roomCode)}:display";

    public static string PlayersGroup(string roomCode) => $"room:{NormalizeRoomCode(roomCode)}:players";

    public static string NormalizeRoomCode(string? roomCode)
    {
        if (string.IsNullOrWhiteSpace(roomCode))
        {
            return string.Empty;
        }

        return roomCode.Trim().ToUpperInvariant();
    }

    public static bool IsValidRoomCode(string? roomCode)
    {
        string normalized = NormalizeRoomCode(roomCode);
        if (normalized.Length is < 4 or > 12)
        {
            return false;
        }

        foreach (char c in normalized)
        {
            if (!char.IsAsciiLetterOrDigit(c))
            {
                return false;
            }
        }

        return true;
    }

    public static int ClampTotalRounds(int totalRounds) => Math.Clamp(totalRounds, 1, 20);

    public static int ClampSongsPerRound(int songsPerRound) => Math.Clamp(songsPerRound, 1, MaxSongsPerRound);

    public static string GenerateRoomCode(int length = 6)
    {
        char[] chars = new char[length];
        for (int i = 0; i < length; i++)
        {
            chars[i] = RoomCodeAlphabet[RandomNumberGenerator.GetInt32(RoomCodeAlphabet.Length)];
        }

        return new string(chars);
    }

    public static IReadOnlyList<PlayerSummaryDto> CapTopPlayers(IEnumerable<PlayerSummaryDto> players) =>
        players
            .OrderByDescending(p => p.TotalScore)
            .ThenBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase)
            .Take(MaxLeaderboardEntries)
            .ToArray();
}
