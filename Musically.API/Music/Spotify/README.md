# Shelf Index: `Musically.API/Music/Spotify`

## Directory Mission
Spotify Premium `IMusicProvider` implementation, OAuth authorization/refresh flow, HTTP paging client, API models, options, and outcome unions (`namespace Musically.API.Music.Spotify;`).

## File Registry

| File | Purpose | Status |
|---|---|---|
| `SpotifyMusicProvider.cs` | `IMusicProvider` implementation (`"spotify"`) coordinating OAuth, playlists, and playback resolution | Active |
| `SpotifyOAuthClient.cs` | OAuth authorize/callback state validation, `IDataProtector` token encryption, and refresh rotation | Active |
| `SpotifyPlaylistApiClient.cs` | Spotify REST paging client (`50`/`100`-item pages), title sanitization, and catalog upsert | Active |
| `SpotifyApiModels.cs` | Internal Spotify HTTP/JSON models and shared `SpotifyHttpHelpers` | Active |
| `SpotifyOptions.cs` | `Spotify` configuration section and dev loopback redirect helper (`127.0.0.1`) | Active |
| `SpotifyPlaylistSummary.cs` | Spotify playlist summary DTO exposed on `/api/music/spotify/playlists` | Active |
| `SpotifyConnectOutcome.cs` / `SpotifyCallbackOutcome.cs` / `SpotifyTokenOutcome.cs` / `SpotifyPlaylistsOutcome.cs` | C# 15 outcome unions and case records for Spotify OAuth and playlist endpoints | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only files in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../../.docs/README.md).
