namespace Musically.API.Auth;

/// <summary>
/// Authentication scheme constants, cookie identifiers, and internal claim names.
/// </summary>
public static class AuthConstants
{
    public const string CookieName = "musically.auth";
    public const string SpotifyStateCookieName = "musically.spotify.state";
    public const string CallbackPath = "/api/auth/callback";
    public const string SignedOutCallbackPath = "/api/auth/signout-callback";
    public const string AdminPolicy = "AdminOnly";
}

/// <summary>
/// Application-specific claim types attached to the encrypted BFF cookie principal.
/// </summary>
public static class MusicallyClaimTypes
{
    public const string UserId = "musically:user_id";
    public const string IsAdmin = "musically:is_admin";
    public const string DisplayName = "musically:display_name";
    public const string AvatarUrl = "musically:avatar_url";
}

/// <summary>
/// Configuration options for the standalone self-hosted Logto OIDC issuer.
/// </summary>
public sealed class LogtoOptions
{
    public const string SectionName = "Logto";

    public string? Authority { get; set; }
    public string? ClientId { get; set; }
    public string? ClientSecret { get; set; }

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(Authority) &&
        !string.IsNullOrWhiteSpace(ClientId) &&
        !string.IsNullOrWhiteSpace(ClientSecret);
}

/// <summary>
/// Application authorization bootstrap options.
/// </summary>
public sealed class AuthOptions
{
    public const string SectionName = "Auth";

    public string? BootstrapAdminEmail { get; set; }

    /// <summary>
    /// Enables the local/CI dev login helper (<c>POST /api/dev/auth/login</c>).
    /// Strictly ignored outside <c>Development</c> and <c>Testing</c> environments.
    /// </summary>
    public bool EnableDevLogin { get; set; }
}
