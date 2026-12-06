using System.Security.Claims;
using Dapper;
using Musically.API.Security;
using Npgsql;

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
    int AverageSolveTimeMs);

/// <summary>
/// Counts of guest rows claimed into a registered user's account.
/// </summary>
public sealed record ClaimGuestResult(
    int ClaimedRooms,
    int ClaimedRoundResults);

public interface IUserSyncService
{
    Task<UserRecord> UpsertUserFromPrincipalAsync(ClaimsPrincipal principal, CancellationToken cancellationToken = default);
    Task<UserRecord?> GetUserByIdAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<UserRecord?> UpdateDisplayNameAsync(Guid userId, string displayName, CancellationToken cancellationToken = default);
    Task<PlayerStatsRecord> GetPlayerStatsAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<ClaimGuestResult> ClaimGuestHistoryAsync(Guid userId, string normalizedPlayerSessionId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Synchronizes Logto OIDC principals into PostgreSQL (`users`) and handles verified-email
/// zero-admin bootstrap promotion cleanly inside an atomic database transaction.
/// </summary>
public sealed class UserSyncService(
    NpgsqlDataSource dataSource,
    Microsoft.Extensions.Options.IOptions<AuthOptions> authOptions) : IUserSyncService
{
    private const long AdminBootstrapAdvisoryLockKey = 7712049L;

    public static ExtractedOidcClaims ExtractOidcClaims(ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);

        string? subject = principal.FindFirstValue("sub")
            ?? principal.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(subject))
        {
            throw new InvalidOperationException("OIDC principal is missing a valid subject claim.");
        }

        string? rawEmail = principal.FindFirstValue("email")
            ?? principal.FindFirstValue(ClaimTypes.Email);
        string? normalizedEmail = string.IsNullOrWhiteSpace(rawEmail)
            ? null
            : rawEmail.Trim().ToLowerInvariant();

        string? rawVerified = principal.FindFirstValue("email_verified");
        bool emailVerified = string.Equals(rawVerified, "true", StringComparison.OrdinalIgnoreCase)
            || string.Equals(rawVerified, "1", StringComparison.Ordinal);

        string displayName = FirstNonEmpty(
            principal.FindFirstValue("name"),
            principal.FindFirstValue(ClaimTypes.Name),
            principal.FindFirstValue("preferred_username"),
            normalizedEmail,
            "Player");

        string? rawAvatar = principal.FindFirstValue("picture");
        string? avatarUrl = string.IsNullOrWhiteSpace(rawAvatar) ? null : rawAvatar.Trim();

        return new ExtractedOidcClaims(
            subject.Trim(),
            normalizedEmail,
            emailVerified,
            displayName,
            avatarUrl);
    }

    public static ClaimsPrincipal EnrichPrincipal(ClaimsPrincipal source, UserRecord user)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(user);

        ClaimsIdentity identity = source.Identity is ClaimsIdentity existing
            ? new ClaimsIdentity(
                existing.Claims.Where(c => !IsManagedClaim(c.Type)),
                existing.AuthenticationType,
                existing.NameClaimType,
                existing.RoleClaimType)
            : new ClaimsIdentity(AuthConstants.CookieName);

        identity.AddClaim(new Claim(MusicallyClaimTypes.UserId, user.UserId.ToString("D")));
        identity.AddClaim(new Claim(MusicallyClaimTypes.IsAdmin, user.IsAdmin ? "true" : "false"));
        identity.AddClaim(new Claim(MusicallyClaimTypes.DisplayName, user.DisplayName));
        if (!string.IsNullOrWhiteSpace(user.AvatarUrl))
        {
            identity.AddClaim(new Claim(MusicallyClaimTypes.AvatarUrl, user.AvatarUrl));
        }

        return new ClaimsPrincipal(identity);
    }

    public async Task<UserRecord> UpsertUserFromPrincipalAsync(
        ClaimsPrincipal principal,
        CancellationToken cancellationToken = default)
    {
        ExtractedOidcClaims extracted = ExtractOidcClaims(principal);
        string? bootstrapEmail = authOptions.Value.BootstrapAdminEmail;

        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);

        bool shouldBootstrap = false;
        if (!string.IsNullOrWhiteSpace(bootstrapEmail) && extracted.EmailVerified)
        {
            await connection.ExecuteAsync(
                new CommandDefinition(
                    "SELECT pg_advisory_xact_lock(@lockKey);",
                    new { lockKey = AdminBootstrapAdvisoryLockKey },
                    transaction,
                    cancellationToken: cancellationToken));

            bool anyExistingAdmin = await connection.ExecuteScalarAsync<bool>(
                new CommandDefinition(
                    "SELECT EXISTS (SELECT 1 FROM users WHERE is_admin = true);",
                    transaction: transaction,
                    cancellationToken: cancellationToken));

            shouldBootstrap = SecurityGuards.ShouldBootstrapAdmin(
                bootstrapEmail,
                extracted.Email,
                extracted.EmailVerified,
                anyExistingAdmin);
        }

        const string upsertSql = """
            INSERT INTO users (logto_subject, email, display_name, avatar_url, is_admin)
            VALUES (@LogtoSubject, @Email, @DisplayName, @AvatarUrl, @IsAdmin)
            ON CONFLICT (logto_subject) DO UPDATE
            SET email = EXCLUDED.email,
                display_name = EXCLUDED.display_name,
                avatar_url = EXCLUDED.avatar_url,
                is_admin = users.is_admin OR EXCLUDED.is_admin,
                updated_at_utc = now()
            RETURNING
                user_id AS UserId,
                logto_subject AS LogtoSubject,
                email AS Email,
                display_name AS DisplayName,
                avatar_url AS AvatarUrl,
                is_admin AS IsAdmin;
            """;

        UserRecord record = await connection.QuerySingleAsync<UserRecord>(
            new CommandDefinition(
                upsertSql,
                new
                {
                    extracted.LogtoSubject,
                    extracted.Email,
                    extracted.DisplayName,
                    extracted.AvatarUrl,
                    IsAdmin = shouldBootstrap
                },
                transaction,
                cancellationToken: cancellationToken));

        await transaction.CommitAsync(cancellationToken);
        return record;
    }

    public async Task<UserRecord?> GetUserByIdAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT
                user_id AS UserId,
                logto_subject AS LogtoSubject,
                email AS Email,
                display_name AS DisplayName,
                avatar_url AS AvatarUrl,
                is_admin AS IsAdmin
            FROM users
            WHERE user_id = @UserId;
            """;

        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await connection.QuerySingleOrDefaultAsync<UserRecord>(
            new CommandDefinition(sql, new { UserId = userId }, cancellationToken: cancellationToken));
    }

    public async Task<UserRecord?> UpdateDisplayNameAsync(
        Guid userId,
        string displayName,
        CancellationToken cancellationToken = default)
    {
        string trimmed = displayName?.Trim() ?? string.Empty;
        if (trimmed.Length is < 1 or > 40)
        {
            throw new ArgumentException("Display name must be between 1 and 40 characters.", nameof(displayName));
        }

        const string sql = """
            UPDATE users
            SET display_name = @DisplayName,
                updated_at_utc = now()
            WHERE user_id = @UserId
            RETURNING
                user_id AS UserId,
                logto_subject AS LogtoSubject,
                email AS Email,
                display_name AS DisplayName,
                avatar_url AS AvatarUrl,
                is_admin AS IsAdmin;
            """;

        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await connection.QuerySingleOrDefaultAsync<UserRecord>(
            new CommandDefinition(
                sql,
                new { UserId = userId, DisplayName = trimmed },
                cancellationToken: cancellationToken));
    }

    public async Task<PlayerStatsRecord> GetPlayerStatsAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        // Aggregate room_players and round_results in independent subqueries so there is zero Cartesian join cross-product.
        const string sql = """
            SELECT
                (SELECT COUNT(*)::int FROM room_players WHERE user_id = @UserId) AS GamesPlayed,
                rr.RoundsSolved,
                rr.TotalPoints,
                rr.AverageSolveTimeMs
            FROM (
                SELECT
                    COUNT(DISTINCT round_id)::int AS RoundsSolved,
                    COALESCE(SUM(points_awarded), 0)::bigint AS TotalPoints,
                    COALESCE(ROUND(AVG(solve_time_ms)), 0)::int AS AverageSolveTimeMs
                FROM round_results
                WHERE user_id = @UserId
            ) rr;
            """;

        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await connection.QuerySingleAsync<PlayerStatsRecord>(
            new CommandDefinition(sql, new { UserId = userId }, cancellationToken: cancellationToken));
    }

    public async Task<ClaimGuestResult> ClaimGuestHistoryAsync(
        Guid userId,
        string normalizedPlayerSessionId,
        CancellationToken cancellationToken = default)
    {
        string trimmed = normalizedPlayerSessionId?.Trim() ?? string.Empty;
        if (!SecurityGuards.IsValidUuidV4(trimmed))
        {
            throw new ArgumentException("playerSessionId must be a valid UUIDv4.", nameof(normalizedPlayerSessionId));
        }

        string canonicalSessionId = trimmed.ToLowerInvariant();

        const string claimRoomsSql = """
            UPDATE room_players
            SET user_id = @UserId
            WHERE player_session_id = @PlayerSessionId
              AND user_id IS NULL;
            """;

        const string claimRoundResultsSql = """
            UPDATE round_results
            SET user_id = @UserId
            WHERE player_session_id = @PlayerSessionId
              AND user_id IS NULL;
            """;

        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);

        int claimedRooms = await connection.ExecuteAsync(
            new CommandDefinition(
                claimRoomsSql,
                new { UserId = userId, PlayerSessionId = canonicalSessionId },
                transaction,
                cancellationToken: cancellationToken));

        int claimedRoundResults = await connection.ExecuteAsync(
            new CommandDefinition(
                claimRoundResultsSql,
                new { UserId = userId, PlayerSessionId = canonicalSessionId },
                transaction,
                cancellationToken: cancellationToken));

        await transaction.CommitAsync(cancellationToken);
        return new ClaimGuestResult(claimedRooms, claimedRoundResults);
    }

    private static string FirstNonEmpty(params string?[] candidates)
    {
        foreach (string? candidate in candidates)
        {
            if (!string.IsNullOrWhiteSpace(candidate))
            {
                return candidate.Trim();
            }
        }

        return "Player";
    }

    private static bool IsManagedClaim(string claimType) =>
        claimType is MusicallyClaimTypes.UserId
            or MusicallyClaimTypes.IsAdmin
            or MusicallyClaimTypes.DisplayName
            or MusicallyClaimTypes.AvatarUrl;
}
