# Shelf Index: `Musically.API/Music`

## Directory Mission
Provider-agnostic music provider interfaces, registry, shared resolution models/unions (`namespace Musically.API.Music;`), and provider implementation subfolders (`Local/`, `Spotify/`).

## File & Folder Registry

| File / Folder | Purpose | Status |
|---|---|---|
| `IMusicProvider.cs` / `IMusicProviderRegistry.cs` / `MusicProviderRegistry.cs` | Pluggable provider abstractions and case-insensitive registry | Active |
| `ResolvedMusicModels.cs` | `CatalogTrackRecord`, `ResolvedMusicTrack`, `ResolvedPlayback`, `MusicProviderDescriptor` | Active |
| `ResolvePlaylistOutcome.cs` / `ResolvePlaybackOutcome.cs` | Provider-agnostic C# 15 outcomes for playlist resolution and playback lookup | Active |
| [`Local/`](Local/) | Built-in local `/media/*` demo provider, track catalog, and startup seeder (`Musically.API.Music.Local`) | Active |
| [`Spotify/`](Spotify/) | Spotify Premium OAuth, token encryption/refresh, API paging, options, and outcomes (`Musically.API.Music.Spotify`) | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these cover everything under `Musically.API/Music/`. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../.docs/README.md).
