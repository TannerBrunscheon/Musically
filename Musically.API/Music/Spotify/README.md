# Shelf Index: `Musically.API/Music/Spotify`

## Directory Mission
Spotify Premium `IMusicProvider` implementation, OAuth authorization/refresh flow, HTTP paging client, and options (`namespace Musically.API.Music.Spotify;`), with HTTP models and outcome unions grouped in [`Models/`](Models/).

## File & Folder Registry

| File / Folder | Purpose | Status |
|---|---|---|
| `SpotifyMusicProvider.cs` | `IMusicProvider` implementation (`"spotify"`) coordinating OAuth, playlists, and playback resolution | Active |
| `SpotifyOAuthClient.cs` | OAuth authorize/callback state validation, `IDataProtector` token encryption, and refresh rotation | Active |
| `SpotifyPlaylistApiClient.cs` | Spotify REST paging client (`50`/`100`-item pages), release-year parsing, title sanitization, and catalog upsert | Active |
| `SpotifyOptions.cs` | `Spotify` configuration section and dev loopback redirect helper (`127.0.0.1`) | Active |
| [`Models/`](Models/) | `SpotifyApiModels.cs`, `SpotifyPlaylistSummary.cs`, `SpotifyConnectOutcome.cs`, `SpotifyCallbackOutcome.cs`, `SpotifyTokenOutcome.cs`, `SpotifyPlaylistsOutcome.cs` | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only items in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../../.docs/README.md).
