using System.Security.Cryptography;
using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Security;

namespace Musically.API.Game;

/// <summary>
/// [Layer 0] Pure domain constants, room identity/group naming, room code validation/generation, and roster capping rules.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public static class RoomDomainRules
{
    public const int MaxLeaderboardEntries = 15;
    public const int MaxSummaryPreviewEntries = 8;
    public const int MaxSongsPerRound = 50;
    public const int DefaultTotalRounds = 3;
    public const string RoomGroupPrefix = "room:";
    private const string HostGroupRole = "host";
    private const string DisplayGroupRole = "display";
    private const string PlayersGroupRole = "players";
    private const string RoomCodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    public static string NormalizeRoomCode(string? roomCode)
    {
        if (string.IsNullOrWhiteSpace(roomCode))
        {
            return string.Empty;
        }

        return roomCode.Trim().ToUpperInvariant();
    }

    public static string HostGroup(string roomCode) => BuildRoomGroup(roomCode, HostGroupRole);

    public static string DisplayGroup(string roomCode) => BuildRoomGroup(roomCode, DisplayGroupRole);

    public static string PlayersGroup(string roomCode) => BuildRoomGroup(roomCode, PlayersGroupRole);

    private static string BuildRoomGroup(string roomCode, string role) =>
        $"{RoomGroupPrefix}{NormalizeRoomCode(roomCode)}:{role}";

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

    public static string ValidatePlayerSessionIdOrThrow(string? playerSessionId)
    {
        string trimmed = playerSessionId?.Trim() ?? string.Empty;
        if (!SecurityGuards.IsValidUuidV4(trimmed))
        {
            throw new ArgumentException("playerSessionId must be a valid UUIDv4.", nameof(playerSessionId));
        }

        return trimmed.ToLowerInvariant();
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
