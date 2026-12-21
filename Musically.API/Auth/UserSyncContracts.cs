namespace Musically.API.Auth;

/// <summary>
/// Authoritative user profile stored in PostgreSQL and mirrored from Logto OIDC claims.
/// </summary>
public sealed record UserRecord(
    Guid UserId,
    string LogtoSubject,
    string? Email,
    string DisplayName,
    string? AvatarUrl,
    bool IsAdmin);

/// <summary>
/// Extracted OIDC userinfo fields prior to database persistence.
/// </summary>
public sealed record ExtractedOidcClaims(
    string LogtoSubject,
    string? Email,
    bool EmailVerified,
    string DisplayName,
    string? AvatarUrl);

/// <summary>
/// Lifetime player statistics aggregated independently across rooms and solved rounds.
/// </summary>
public sealed record PlayerStatsRecord(
    int GamesPlayed,
    int RoundsSolved,
    long TotalPoints,
    int AverageSolveTimeMs,
    int MatchWins = 0,
    int FirstPlaceFinishes = 0,
    int AvgPointsPerGuessedSong = 0);

public sealed class UsernameAlreadyTakenException(string displayName)
    : Exception($"Username '{displayName}' is already taken.");

/// <summary>
/// Counts of guest rows claimed into a registered user's account.
/// </summary>
public sealed record ClaimGuestResult(
    int ClaimedRooms,
    int ClaimedRoundResults,
    string? AdoptedDisplayName = null);
