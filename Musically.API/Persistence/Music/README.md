# Shelf Index: `Musically.API/Persistence/Music`

## Directory Mission
Track catalog and encrypted user music connection persistence abstractions, shared validation/normalization helpers, union outcomes, and Postgres/InMemory implementations (`namespace Musically.API.Persistence.Music;`).

## File Registry

| File | Purpose | Status |
|---|---|---|
| `UserMusicConnectionRecord.cs` / `IMusicConnectionStore.cs` | Encrypted OAuth connection record and store abstraction | Active |
| `PostgresMusicConnectionStore.cs` / `InMemoryMusicConnectionStore.cs` | PostgreSQL (`user_music_connections`) and in-memory connection stores | Active |
| `TrackCatalogContracts.cs` / `ITrackCatalogService.cs` / `TrackCatalogHelpers.cs` | Catalog input/error records, service interface, and shared validation/sanitization helpers | Active |
| `CreateTrackOutcome.cs` / `UpdateTrackOutcome.cs` / `DeleteTrackOutcome.cs` | C# 15 outcomes for catalog CRUD operations | Active |
| `PostgresTrackCatalogService.cs` / `InMemoryTrackCatalogService.cs` | PostgreSQL (`tracks`) and `InMemoryRoomDatabase`-backed catalog implementations | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only files in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../../.docs/README.md).
