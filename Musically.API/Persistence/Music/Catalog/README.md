# Shelf Index: `Musically.API/Persistence/Music/Catalog`

## Directory Mission
Track catalog persistence contracts, validation/sanitization helpers, C# 15 CRUD outcome unions, and concrete `Postgres/` / `InMemory/` implementations (`tracks`).

## File & Folder Registry

| File / Folder | Purpose | Status |
|---|---|---|
| `ITrackCatalogService.cs` / `TrackCatalogContracts.cs` / `TrackCatalogHelpers.cs` | Service interface, inputs/error records, and validation/sanitization helpers (`Musically.API.Persistence.Music.Catalog`) | Active |
| `CreateTrackOutcome.cs` / `UpdateTrackOutcome.cs` / `DeleteTrackOutcome.cs` | C# 15 outcome unions for catalog CRUD | Active |
| `Postgres/` | `PostgresTrackCatalogService.cs` (`Musically.API.Persistence.Music.Catalog.Postgres`) | Active |
| `InMemory/` | `InMemoryTrackCatalogService.cs` (`Musically.API.Persistence.Music.Catalog.InMemory`) | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only items in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../../../.docs/README.md).
