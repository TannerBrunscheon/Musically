# Shelf Index: `Musically.API/Persistence/Projectors`

## Directory Mission
Asynchronous event-log writers and reactive relational SQL projectors (`Musically.API.Persistence.Projectors`) consuming causal `RoomEventEnvelope` + `RoomRelationalProjection` items from Layer `0` `IRoomEventSink`, with concrete storage implementations isolated into [`Postgres/`](Postgres/) and [`InMemory/`](InMemory/).

## File & Folder Registry

| File / Folder | Purpose | Status |
|---|---|---|
| `IRoomEventRelationalProjector.cs` | `ProjectedRoomEventItem`, `IRoomEventRelationalProjector`, and `IRoomEventProjectorBackend` abstractions | Active |
| `RoomEventPersistenceHostedService.cs` | Bounded `Channel` (`25 ms` / `200` items) batching causal `room_events`, `room_snapshots`, and reactive relational projections | Active |
| `RoomEventRelationalProjector.cs` | Sequence-ordered router batching consecutive `PartSolvedEvent`s and projecting lifecycle, playback, queue, and moderation events idempotently | Active |
| `Postgres/` | `PostgresRoomEventProjectorBackend` (`Musically.API.Persistence.Projectors.Postgres`) transactional batch SQL projector | Active |
| `InMemory/` | `InMemoryRoomEventProjectorBackend` and synchronous `InMemoryRoomEventSink` (`Musically.API.Persistence.Projectors.InMemory`) for InMemory parity tests | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only items in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../../.docs/README.md).
