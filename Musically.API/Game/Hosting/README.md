# Shelf Index: `Musically.API/Game/Hosting`

## Directory Mission
Strictly Layer `0` asynchronous batched PostgreSQL persistence sinks (`RoundPersistenceHostedService`, `RoomEventPersistenceHostedService`) and immutable queued solve event records (`RoundSolveEvent`) running off the hot path.

## File Registry

| File | Purpose | Status |
|---|---|---|
| `RoundPersistenceHostedService.cs` | Batched asynchronous `Channel<RoundSolveEvent>` PostgreSQL writer (`ISolveEventSink`) | Active |
| `RoomEventPersistenceHostedService.cs` | Bounded `Channel` batch writer for causal `room_events` and round-boundary `room_snapshots` (`IRoomEventSink`) | Active |
| `RoundSolveEvent.cs` | Immutable queued solve persistence event record (`Normalized()`) | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only files in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../../.docs/README.md).
