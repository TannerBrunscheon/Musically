# Shelf Index: `Musically.API/Game/Tick`

## Directory Mission
Pure Layer `2` (`EngineTier.Feature`) tick evaluators (`RoomTickDecisions`, `SummaryTickDecisions`) and discriminated outcomes (`RoomTickOutcome`, `SummaryTickOutcome`) consumed by Layer `3` `RoomGrain` timers without Orleans runtime, SignalR, or database dependencies.

## File Registry

| File | Purpose | Status |
|---|---|---|
| `RoomTickOutcome.cs` | C# 15 `union RoomTickOutcome` (`NoTickAction`, `PauseRoundTickAction`, `RevealCharactersTickAction`) + shared tick actions | Active |
| `RoomTickDecisions.cs` | Pure `250 ms` active-room tick evaluator computing reveal chunks, host disconnect timeout pauses, and round expiry | Active |
| `SummaryTickOutcome.cs` | C# 15 `union SummaryTickOutcome` (`DeferSummaryAction`, `AdvanceRoundSummaryAction`, `FinishGameSummaryAction`) | Active |
| `SummaryTickDecisions.cs` | Pure summary hold evaluator gating auto-advance on Stage reveal completion and hold expiration | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only files in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../../.docs/README.md).
