using System.Security.Claims;

namespace Musically.API.Auth;

public interface IUserSyncService
{
    Task<UserRecord> UpsertUserFromPrincipalAsync(ClaimsPrincipal principal, CancellationToken cancellationToken = default);
    Task<UserRecord?> GetUserByIdAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<UserRecord?> UpdateDisplayNameAsync(Guid userId, string displayName, CancellationToken cancellationToken = default);
    Task<PlayerStatsRecord> GetPlayerStatsAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<ClaimGuestResult> ClaimGuestHistoryAsync(Guid userId, string normalizedPlayerSessionId, CancellationToken cancellationToken = default);
    Task<ClaimGuestResult> ClaimGuestHistoryAsync(
        Guid userId,
        string normalizedPlayerSessionId,
        bool adoptGuestDisplayName,
        CancellationToken cancellationToken = default) =>
        ClaimGuestHistoryAsync(userId, normalizedPlayerSessionId, cancellationToken);
    Task<string> SuggestGuestUsernameAsync(string? roomCode = null, CancellationToken cancellationToken = default) =>
        Task.FromResult(GuestUsernameGenerator.GenerateCandidate());
}
