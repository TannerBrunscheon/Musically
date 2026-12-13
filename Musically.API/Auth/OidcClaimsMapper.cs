using System.Security.Claims;

namespace Musically.API.Auth;

/// <summary>
/// Pure Logto OIDC claim extraction and cookie-principal enrichment helpers.
/// </summary>
public static class OidcClaimsMapper
{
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
