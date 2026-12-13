# Shelf Index: `Musically.API/Music`

## Directory Mission
Pluggable music provider interfaces, registry, C# 15 outcome unions (`1` union per file), local demo MP3 catalog/seeder, and decomposed Spotify OAuth/API client collaborators.

## File Registry

| File | Purpose | Status |
|---|---|---|
| `IMusicProvider.cs` / `IMusicProviderRegistry.cs` / `MusicProviderRegistry.cs` | Pluggable provider abstractions and case-insensitive registry | Active |
| `ResolvedMusicModels.cs` | `CatalogTrackRecord`, `ResolvedMusicTrack`, `ResolvedPlayback`, `MusicProviderDescriptor`, `SpotifyPlaylistSummary` | Active |
| `ResolvePlaylistOutcome.cs` / `ResolvePlaybackOutcome.cs` | C# 15 outcomes for playlist track resolution and track playback URL lookup | Active |
| `SpotifyConnectOutcome.cs` / `SpotifyCallbackOutcome.cs` / `SpotifyTokenOutcome.cs` / `SpotifyPlaylistsOutcome.cs` | C# 15 outcomes for Spotify OAuth connect, callback, refresh token, and playlist listing | Active |
| `SpotifyMusicProvider.cs` / `SpotifyOAuthClient.cs` / `SpotifyPlaylistApiClient.cs` / `SpotifyApiModels.cs` / `SpotifyOptions.cs` | Decomposed Spotify Premium integration, token encryption, API paging, and options | Active |
| `LocalDemoMusicProvider.cs` / `LocalDemoTrackCatalog.cs` / `LocalDemoTrackSeeder.cs` | Built-in local `/media/*` demo provider, catalog definitions, and startup seeder | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only files in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../.docs/README.md).
