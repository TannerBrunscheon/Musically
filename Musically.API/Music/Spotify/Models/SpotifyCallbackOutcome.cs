namespace Musically.API.Music.Spotify;

public sealed record SpotifyCallbackSuccess(string ReturnUrl);

public sealed record SpotifyCallbackDenied(string ReturnUrl, string Error);

public sealed record SpotifyCallbackUpstreamError(string ReturnUrl, string ErrorCode);

public sealed record SpotifyCallbackInvalidState(string Message);

public sealed record SpotifyCallbackNotConfigured(string Message);

public union SpotifyCallbackOutcome(
    SpotifyCallbackSuccess,
    SpotifyCallbackDenied,
    SpotifyCallbackUpstreamError,
    SpotifyCallbackInvalidState,
    SpotifyCallbackNotConfigured);
