# Shelf Index: `Musically.API/Game/Hosting`

## Directory Mission
Async batched persistence hosted services (`RoundPersistenceHostedService`, `RoomEventPersistenceHostedService`), solve event records (`RoundSolveEvent`), and pure tick decision evaluators/unions (`RoomTickDecisions`, `SummaryTickDecisions`) consumed by `RoomGrain`.

## File Registry

| File | Purpose | Status |
|---|---|---|
| `RoundPersistenceHostedService.cs` | Batched asynchronous `Channel<RoundSolveEvent>` PostgreSQL writer (`ISolveEventSink`) | Active |
| `RoomEventPersistenceHostedService.cs` | Bounded `Channel` batch writer for causal `room_events` and round-boundary `room_snapshots` (`IRoomEventSink`) | Active |
| `RoundSolveEvent.cs` | Immutable queued solve persistence event record (`Normalized()`) | Active |
| `RoomTickOutcome.cs` | C# 15 `union RoomTickOutcome` (`NoTickAction`, `PauseRoundTickAction`, `RevealCharactersTickAction`, `EndRoundTickAction`) | Active |
| `SummaryTickOutcome.cs` | C# 15 `union SummaryTickOutcome` (`DeferSummaryAction`, `AdvanceRoundSummaryAction`, `FinishGameSummaryAction`) | Active |
| `RoomTickDecisions.cs` | Pure `250 ms` tick evaluation for reveal schedules, early-end, timeout pause, and round expiry | Active |
| `SummaryTickDecisions.cs` | Pure summary hold evaluation, Stage completion gating, and failure timer reset | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only files in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../../.docs/README.md).
