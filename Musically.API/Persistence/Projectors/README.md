# Shelf Index: `Musically.API/Persistence/Projectors`

## Directory Mission
Asynchronous event-log writers and reactive relational SQL projectors (`Musically.API.Persistence.Projectors`) consuming causal `RoomEventEnvelope` + `RoomRelationalProjection` items from Layer `0` `IRoomEventSink`.

## File Registry

| File | Purpose | Status |
|---|---|---|
| `IRoomEventRelationalProjector.cs` | `ProjectedRoomEventItem`, `IRoomEventRelationalProjector`, and `IRoomEventProjectorBackend` abstractions | Active |
| `RoomEventPersistenceHostedService.cs` | Bounded `Channel` (`25 ms` / `200` items) batching causal `room_events`, `room_snapshots`, and reactive relational projections | Active |
| `RoomEventRelationalProjector.cs` | Sequence-ordered router batching consecutive `PartSolvedEvent`s and projecting lifecycle, playback, queue, and moderation events idempotently | Active |
| `PostgresRoomEventProjectorBackend.cs` | PostgreSQL transactional batch SQL projector (`rounds`, `rooms`, `room_players`, `round_results`, `round_plans`, `game_round_player_scores`) | Active |
| `InMemoryRoomEventProjectorBackend.cs` | In-memory database relational state projector matching PostgreSQL semantics for InMemory parity tests | Active |
| `InMemoryRoomEventSink.cs` | Synchronous in-memory `IRoomEventSink` appending to `IRoomEventStore` and invoking `IRoomEventRelationalProjector` | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only files in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../../.docs/README.md).
