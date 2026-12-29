# Shelf Index: `Musically.API/Persistence`

## Directory Mission
Role-segregated PostgreSQL persistence abstractions, records, reactive projectors, and shared helpers split by domain (`Rooms/`, `RoomState/`, `Projectors/`, `Leagues/`, `Music/Connections/`, `Music/Catalog/`). PostgreSQL is the sole persistence backend (ADR 12).

## Subdirectory Registry

| Directory | Purpose | Status |
|---|---|---|
| [`Shared/`](Shared/) | Input validation/normalization (`RoomInputGuards`) and Postgres transaction/enum helpers (`PostgresPersistenceHelpers`) | Active |
| [`Rooms/`](Rooms/) | 3 room directory role interfaces + DTO records at root, with [`Postgres/`](Rooms/Postgres/) implementations | Active |
| [`RoomState/`](RoomState/) | 6 room-state role interfaces + persistence request records at root, with [`Postgres/`](RoomState/Postgres/) implementations (`IPlaybackStateStore` retired in `#166`) | Active |
| [`Projectors/`](Projectors/) | `RoomEventPersistenceHostedService` & `RoomEventRelationalProjector` contracts/router at root, with [`Postgres/`](Projectors/Postgres/) implementation | Active |
| [`Music/`](Music/) | Music persistence domain folders: [`Connections/`](Music/Connections/) (`user_music_connections`) and [`Catalog/`](Music/Catalog/) (`tracks`) | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these cover all persistence modules under `Musically.API/Persistence/`. For project-wide documentation, consult the Master Floor Map at [`.docs/README.md`](../../.docs/README.md).
