# Shelf Index: `Musically.API/Persistence/Music`

## Directory Mission
Music persistence domains cleanly separated into Host OAuth connections (`Connections/`) and track catalog management (`Catalog/`).

## Subdirectory Registry

| Subfolder | Purpose | Status |
|---|---|---|
| [`Connections/`](Connections/) | `IMusicConnectionStore`, `UserMusicConnectionRecord`, and `Postgres/` / `InMemory/` stores | Active |
| [`Catalog/`](Catalog/) | `ITrackCatalogService`, catalog CRUD inputs/unions, `TrackCatalogHelpers`, and `Postgres/` / `InMemory/` services | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these cover everything under `Musically.API/Persistence/Music/`. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../../.docs/README.md).
