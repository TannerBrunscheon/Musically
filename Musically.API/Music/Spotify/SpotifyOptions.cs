namespace Musically.API.Music.Spotify;

/// <summary>
/// Configuration options for Spotify Web API and OAuth 2.0 Authorization Code integration.
/// </summary>
public sealed class SpotifyOptions
{
    public const string SectionName = "Spotify";

    public const string DefaultScopes =
        "streaming user-read-email user-read-private playlist-read-private playlist-read-collaborative user-modify-playback-state";

    public string? ClientId { get; set; }
    public string? ClientSecret { get; set; }
    public string Scopes { get; set; } = DefaultScopes;
    public string? RedirectUri { get; set; }

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(ClientId) &&
        !string.IsNullOrWhiteSpace(ClientSecret);

    public string EffectiveScopes =>
        string.IsNullOrWhiteSpace(Scopes) ? DefaultScopes : Scopes.Trim();

    /// <summary>
    /// Resolves the Spotify OAuth callback URI, normalizing <c>localhost</c> to <c>127.0.0.1</c>
    /// in Development to satisfy Spotify's loopback redirect URI policy.
    /// </summary>
    public string ResolveCallbackUri(string requestScheme, HostString requestHost, bool isDevelopment)
    {
        if (!string.IsNullOrWhiteSpace(RedirectUri) &&
            Uri.TryCreate(RedirectUri.Trim(), UriKind.Absolute, out Uri? configuredUri))
        {
            return NormalizeLoopbackUri(configuredUri, isDevelopment);
        }

        if (string.IsNullOrWhiteSpace(requestScheme) || !requestHost.HasValue)
        {
            throw new InvalidOperationException("Cannot resolve Spotify callback URI without a valid request host.");
        }

        string normalizedHostName = isDevelopment &&
            string.Equals(requestHost.Host, "localhost", StringComparison.OrdinalIgnoreCase)
            ? "127.0.0.1"
            : requestHost.Host;

        HostString effectiveHost = requestHost.Port.HasValue
            ? new HostString(normalizedHostName, requestHost.Port.Value)
            : new HostString(normalizedHostName);

        return $"{requestScheme.Trim()}://{effectiveHost.ToUriComponent()}/api/music/spotify/callback";
    }

    public string ResolveCallbackUri(HttpRequest request, bool isDevelopment)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ResolveCallbackUri(request.Scheme, request.Host, isDevelopment);
    }

    private static string NormalizeLoopbackUri(Uri uri, bool isDevelopment)
    {
        if (isDevelopment && string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            UriBuilder builder = new(uri) { Host = "127.0.0.1" };
            return builder.Uri.GetLeftPart(UriPartial.Path);
        }

        return uri.GetLeftPart(UriPartial.Path);
    }
}
