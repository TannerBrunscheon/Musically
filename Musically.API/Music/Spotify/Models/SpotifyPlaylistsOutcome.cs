namespace Musically.API.Music.Spotify;

public sealed record SpotifyPlaylistsSuccess(IReadOnlyList<SpotifyPlaylistSummary> Playlists);

public sealed record SpotifyPlaylistsNotConfigured(string Message);

public sealed record SpotifyPlaylistsNotConnected(string Message);

public sealed record SpotifyPlaylistsUpstreamError(string Message);

public union SpotifyPlaylistsOutcome(
    SpotifyPlaylistsSuccess,
    SpotifyPlaylistsNotConfigured,
    SpotifyPlaylistsNotConnected,
    SpotifyPlaylistsUpstreamError);
