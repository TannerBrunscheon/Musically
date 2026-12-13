namespace Musically.API.Music.Spotify;

public sealed record SpotifyTokenSuccess(string AccessToken, DateTimeOffset ExpiresAtUtc);

public sealed record SpotifyTokenNotConfigured(string Message);

public sealed record SpotifyTokenNotConnected(string Message);

public sealed record SpotifyTokenRefreshFailed(string Message);

public union SpotifyTokenOutcome(
    SpotifyTokenSuccess,
    SpotifyTokenNotConfigured,
    SpotifyTokenNotConnected,
    SpotifyTokenRefreshFailed);
