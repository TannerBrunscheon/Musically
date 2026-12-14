# Shelf Index: `Musically.API/Persistence`

## Directory Mission
Role-segregated persistence abstractions, records, reactive projectors, shared helpers, and backend implementations split by domain (`Rooms/`, `RoomState/`, `Projectors/`, `Music/Connections/`, `Music/Catalog/`) and concrete storage backend (`Postgres/` vs `InMemory/`).

## Subdirectory Registry

| Directory | Purpose | Status |
|---|---|---|
| [`Shared/`](Shared/) | Input validation/normalization (`RoomInputGuards`), Postgres transaction/enum helpers (`PostgresPersistenceHelpers`), and unified `InMemoryRoomDatabase` + entries | Active |
| [`Rooms/`](Rooms/) | 3 room directory role interfaces + DTO records at root, with [`Postgres/`](Rooms/Postgres/) & [`InMemory/`](Rooms/InMemory/) implementations | Active |
| [`RoomState/`](RoomState/) | 7 room-state role interfaces + persistence request records at root, with [`Postgres/`](RoomState/Postgres/) & [`InMemory/`](RoomState/InMemory/) implementations | Active |
| [`Projectors/`](Projectors/) | `RoomEventPersistenceHostedService` & `RoomEventRelationalProjector` contracts/router at root, with [`Postgres/`](Projectors/Postgres/) & [`InMemory/`](Projectors/InMemory/) implementations | Active |
| [`Music/`](Music/) | Music persistence domain folders: [`Connections/`](Music/Connections/) (`user_music_connections`) and [`Catalog/`](Music/Catalog/) (`tracks`) | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these cover all persistence modules under `Musically.API/Persistence/`. For project-wide documentation, consult the Master Floor Map at [`.docs/README.md`](../../.docs/README.md).
