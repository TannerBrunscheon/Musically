using System.Security.Cryptography;
using System.Text;

namespace Musically.API.Security;

/// <summary>
/// Pure, unit-testable security validation helpers covering Open Redirect guards,
/// CSWSH WebSocket Origin checks, CSRF checks, token hashing, UUIDv4 validation,
/// and verified-email admin bootstrap rules.
/// </summary>
public static class SecurityGuards
{
    private static readonly HashSet<string> MutatingMethods = new(StringComparer.OrdinalIgnoreCase)
    {
        HttpMethods.Post,
        HttpMethods.Put,
        HttpMethods.Patch,
        HttpMethods.Delete
    };

    /// <summary>
    /// Validates that a return URL is strictly local (root-relative path starting with '/',
    /// never protocol-relative '//' or backslash '/\'). Null/empty is NOT considered valid unless normalized first.
    /// </summary>
    public static bool IsLocalReturnUrl(string? returnUrl)
    {
        if (string.IsNullOrWhiteSpace(returnUrl))
        {
            return false;
        }

        if (returnUrl.Length > 2048 || !returnUrl.StartsWith('/'))
        {
            return false;
        }

        if (returnUrl.StartsWith("//", StringComparison.Ordinal) ||
            returnUrl.StartsWith("/\\", StringComparison.Ordinal))
        {
            return false;
        }

        foreach (char c in returnUrl)
        {
            if (char.IsControl(c) || c == '\\')
            {
                return false;
            }
        }

        return Uri.TryCreate(returnUrl, UriKind.Relative, out _);
    }

    /// <summary>
    /// Validates whether an HTTP Origin header is permitted either by explicit CORS allowed origins
    /// or exact same-origin match against the incoming request scheme and host (after ForwardedHeaders).
    /// </summary>
    public static bool IsAllowedOrigin(
        string? originHeader,
        string requestScheme,
        HostString requestHost,
        IReadOnlyCollection<string> configuredAllowedOrigins)
    {
        if (!TryNormalizeAuthority(originHeader, out string normalizedOrigin))
        {
            return false;
        }

        foreach (string allowed in configuredAllowedOrigins)
        {
            if (TryNormalizeAuthority(allowed, out string normalizedAllowed) &&
                string.Equals(normalizedOrigin, normalizedAllowed, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        if (requestHost.HasValue &&
            !string.IsNullOrWhiteSpace(requestScheme) &&
            TryNormalizeAuthority($"{requestScheme}://{requestHost.Value}", out string requestAuthority))
        {
            return string.Equals(normalizedOrigin, requestAuthority, StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }

    /// <summary>
    /// Attempts to normalize a URL or Origin string to its scheme://host[:port] authority.
    /// </summary>
    public static bool TryNormalizeAuthority(string? value, out string normalizedAuthority)
    {
        normalizedAuthority = string.Empty;
        if (string.IsNullOrWhiteSpace(value) ||
            string.Equals(value.Trim(), "null", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!Uri.TryCreate(value.Trim(), UriKind.Absolute, out Uri? uri))
        {
            return false;
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        normalizedAuthority = uri.GetLeftPart(UriPartial.Authority).TrimEnd('/');
        return !string.IsNullOrWhiteSpace(normalizedAuthority);
    }

    /// <summary>
    /// Returns true if an API request uses an unsafe HTTP method requiring CSRF validation.
    /// OIDC callback routes rely on signed correlation/state protection rather than custom XHR headers.
    /// </summary>
    public static bool RequiresCsrfCheck(string method, PathString path) =>
        path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase) &&
        !path.Equals(Auth.AuthConstants.CallbackPath, StringComparison.OrdinalIgnoreCase) &&
        MutatingMethods.Contains(method);

    /// <summary>
    /// Validates CSRF defense headers on mutating /api/* calls: requires a non-empty
    /// X-Requested-With header AND a permitted Origin (or Referer origin if Origin is omitted).
    /// </summary>
    public static bool ValidateCsrfHeaders(
        IHeaderDictionary headers,
        string requestScheme,
        HostString requestHost,
        IReadOnlyCollection<string> configuredAllowedOrigins)
    {
        string requestedWith = headers["X-Requested-With"].ToString();
        if (string.IsNullOrWhiteSpace(requestedWith))
        {
            return false;
        }

        if (headers.Origin.Count > 1)
        {
            return false;
        }

        string? origin = headers.Origin.FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(origin))
        {
            return IsAllowedOrigin(origin, requestScheme, requestHost, configuredAllowedOrigins);
        }

        if (headers.Referer.Count > 1)
        {
            return false;
        }

        string? referer = headers.Referer.FirstOrDefault();
        return !string.IsNullOrWhiteSpace(referer) &&
               IsAllowedOrigin(referer, requestScheme, requestHost, configuredAllowedOrigins);
    }

    /// <summary>
    /// Determines whether an incoming verified Logto login should bootstrap the very first admin.
    /// Requires email_verified == true, exact case-insensitive email match, and zero existing admins.
    /// </summary>
    public static bool ShouldBootstrapAdmin(
        string? bootstrapAdminEmail,
        string? userEmail,
        bool emailVerified,
        bool anyExistingAdmin)
    {
        if (anyExistingAdmin || !emailVerified)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(bootstrapAdminEmail) || string.IsNullOrWhiteSpace(userEmail))
        {
            return false;
        }

        return string.Equals(
            bootstrapAdminEmail.Trim(),
            userEmail.Trim(),
            StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Validates canonical hyphenated RFC 4122 UUIDv4 strings used for guest playerSessionId values.
    /// </summary>
    public static bool IsValidUuidV4(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length != 36)
        {
            return false;
        }

        if (!Guid.TryParseExact(value, "D", out _))
        {
            return false;
        }

        // Canonical UUIDv4: xxxxxxxx-xxxx-4xxx-[89ab]xxx-xxxxxxxxxxxx
        char versionChar = value[14];
        char variantChar = char.ToLowerInvariant(value[19]);
        return versionChar == '4' && variantChar is '8' or '9' or 'a' or 'b';
    }

    /// <summary>
    /// Generates a URL-safe 256-bit cryptographically random host token.
    /// </summary>
    public static string GenerateHostToken()
    {
        byte[] bytes = RandomNumberGenerator.GetBytes(32);
        return Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    /// <summary>
    /// Computes lowercase SHA-256 hex digest of a secret host token for PostgreSQL storage.
    /// </summary>
    public static string HashHostToken(string hostToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hostToken);
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(hostToken));
        return Convert.ToHexStringLower(hash);
    }

    /// <summary>
    /// Constant-time comparison between a caller-supplied host token and a stored SHA-256 hex digest.
    /// </summary>
    public static bool VerifyHostToken(string? candidateToken, string? storedHashHex)
    {
        if (string.IsNullOrWhiteSpace(candidateToken) || string.IsNullOrWhiteSpace(storedHashHex))
        {
            return false;
        }

        try
        {
            byte[] storedBytes = Convert.FromHexString(storedHashHex);
            byte[] candidateBytes = SHA256.HashData(Encoding.UTF8.GetBytes(candidateToken));
            return storedBytes.Length == candidateBytes.Length &&
                   CryptographicOperations.FixedTimeEquals(candidateBytes, storedBytes);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>
    /// Builds a Logto OIDC end-session redirect URL when Logto authority/clientId and request host are valid.
    /// </summary>
    public static string? BuildLogtoEndSessionUrl(
        string? authority,
        string? clientId,
        string? idTokenHint,
        string requestScheme,
        HostString requestHost,
        string signOutCallbackPath)
    {
        if (!TryNormalizeAuthority(authority, out _ ) ||
            string.IsNullOrWhiteSpace(clientId) ||
            !requestHost.HasValue ||
            string.IsNullOrWhiteSpace(requestScheme))
        {
            return null;
        }

        string baseAuthority = authority!.Trim().TrimEnd('/');
        string normalizedCallbackPath = signOutCallbackPath.StartsWith('/')
            ? signOutCallbackPath
            : "/" + signOutCallbackPath;
        string postLogoutRedirectUri = $"{requestScheme}://{requestHost.Value}{normalizedCallbackPath}";

        List<string> queryParts =
        [
            $"client_id={Uri.EscapeDataString(clientId.Trim())}",
            $"post_logout_redirect_uri={Uri.EscapeDataString(postLogoutRedirectUri)}"
        ];

        if (!string.IsNullOrWhiteSpace(idTokenHint))
        {
            queryParts.Add($"id_token_hint={Uri.EscapeDataString(idTokenHint)}");
        }

        return $"{baseAuthority}/session/end?{string.Join('&', queryParts)}";
    }
}
