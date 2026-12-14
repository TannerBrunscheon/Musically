using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Security;

namespace Musically.API.Persistence.Shared;

public static class RoomInputGuards
{
    public static string ValidateRoomCodeOrThrow(string? roomCode)
    {
        string normalized = RoomDomainRules.NormalizeRoomCode(roomCode);
        if (!RoomDomainRules.IsValidRoomCode(normalized))
        {
            throw new ArgumentException("Invalid room code format.", nameof(roomCode));
        }

        return normalized;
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

    public static string NormalizeDisplayName(string? value, string fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        string trimmed = value.Trim();
        return trimmed.Length <= 40 ? trimmed : trimmed[..40];
    }

    public static string NormalizeRequiredProviderType(string providerType)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerType);
        return providerType.Trim().ToLowerInvariant();
    }

    public static RoomPlayersPageDto BuildPageFromSortedRoster(
        string roomCode,
        IReadOnlyList<PlayerSummaryDto> sortedAllPlayers,
        int page,
        int pageSize) =>
        RoomStateProjections.BuildPageFromSortedRoster(roomCode, sortedAllPlayers, page, pageSize);
}
