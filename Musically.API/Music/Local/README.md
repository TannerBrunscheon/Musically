# Shelf Index: `Musically.API/Music/Local`

## Directory Mission
Built-in `/media/*` local demo music provider (`IMusicProvider` adapter), bundled 5-track catalog definitions, and startup seeder (`namespace Musically.API.Music.Local;`).

## File Registry

| File | Purpose | Status |
|---|---|---|
| `LocalDemoMusicProvider.cs` | `IMusicProvider` implementation (`"local"`) serving bundled demo MP3s via `ITrackCatalogService` | Active |
| `LocalDemoTrackCatalog.cs` | Canonical metadata and whitelisted media filename map for the 5 bundled demo tracks | Active |
| `LocalDemoTrackSeeder.cs` | Startup `IHostedService` idempotently seeding bundled demo tracks | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only files in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../../.docs/README.md).
