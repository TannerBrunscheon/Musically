using Musically.API.Contracts;
using Musically.API.Hubs;
using Musically.API.Security;

namespace Musically.API.Persistence.Shared;

public static class RoomInputGuards
{
    public static string ValidateRoomCodeOrThrow(string? roomCode)
    {
        string normalized = GameGroupNames.NormalizeRoomCode(roomCode);
        if (!GameGroupNames.IsValidRoomCode(normalized))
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
        int pageSize)
    {
        int clampedPageSize = Math.Clamp(pageSize, 1, 50);
        int totalCount = sortedAllPlayers.Count;
        int totalPages = Math.Max(1, (int)Math.Ceiling(totalCount / (double)clampedPageSize));
        int clampedPage = Math.Clamp(page, 1, totalPages);
        int skip = (clampedPage - 1) * clampedPageSize;

        IReadOnlyList<PlayerSummaryDto> pageSlice = sortedAllPlayers
            .Skip(skip)
            .Take(clampedPageSize)
            .ToArray();

        return new RoomPlayersPageDto(roomCode, totalCount, clampedPage, clampedPageSize, totalPages, pageSlice);
    }
}
