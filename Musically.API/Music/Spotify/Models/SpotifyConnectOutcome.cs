namespace Musically.API.Music.Spotify;

public sealed record SpotifyConnectInvalidReturnUrl(string Message);

public sealed record SpotifyConnectNotConfigured(string Message);

public sealed record SpotifyConnectRedirect(string AuthorizationUrl, string Nonce = "");

public union SpotifyConnectOutcome(
    SpotifyConnectInvalidReturnUrl,
    SpotifyConnectNotConfigured,
    SpotifyConnectRedirect);
