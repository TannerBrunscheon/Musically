# Shelf Index: `Musically.Tests/Music`

## Directory Mission
Focused unit and integration suites for Spotify OAuth/API paging, `/media/*` / `/api/music/*` / `/api/tracks/*` HTTP endpoints, custom/Spotify `GameHub` room play, `InMemoryTrackCatalogService`, and `DependencyInjection` wiring (`MusicProvidersAndControllersTests.cs` retired).

## File Registry

| File | Purpose | Status |
|---|---|---|
| `SpotifyMusicProviderTests.cs` | Loopback callback, clip window, OAuth state/encryption, pagination (`50+` / `7+` pages), playlist ID, and playback resolution tests | Active |
| `MediaAndCatalogControllersTests.cs` | `MediaController` range streaming, `MusicController` OAuth/CSRF, and `TracksController` admin-only CRUD HTTP tests | Active |
| `MusicProviderHubAndPostgresTests.cs` | Custom mock provider + Spotify WS hub E2E and full Postgres 17 seeder/encryption/catalog/recovery tests | Active |
| `MusicCatalogAndDependencyInjectionTests.cs` | `InMemoryTrackCatalogService` validation CRUD and `AddMusicallyPersistence`/`MusicProviders`/`GameEngine` DI graph tests | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only files in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../.docs/README.md).
