# Shelf Index: `Musically.API/Persistence/Music/Connections`

## Directory Mission
Encrypted Host OAuth token connection persistence (`user_music_connections`, `IMusicConnectionStore`) with concrete `Postgres/` and `InMemory/` storage backends.

## File & Folder Registry

| File / Folder | Purpose | Status |
|---|---|---|
| `IMusicConnectionStore.cs` / `UserMusicConnectionRecord.cs` | Connection store interface and DTO record (`Musically.API.Persistence.Music.Connections`) | Active |
| `Postgres/` | `PostgresMusicConnectionStore.cs` (`Musically.API.Persistence.Music.Connections.Postgres`) | Active |
| `InMemory/` | `InMemoryMusicConnectionStore.cs` (`Musically.API.Persistence.Music.Connections.InMemory`) | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only items in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../../../.docs/README.md).
