# Shelf Index: `Musically.API/Game/Guessing`

## Directory Mission
Layer 3 zero-DB hot-path guess evaluation (`GuessEvaluationService`), pure matching/cooldown/scoring decisions (`GuessEvaluationDecisions`), and `GuessOutcome` union.

## File Registry

| File | Purpose | Status |
|---|---|---|
| `GuessOutcome.cs` | C# 15 `union GuessOutcome` (`GuessRejectedOutcome`, `GuessAcceptedOutcome`) | Active |
| `GuessEvaluationDecisions.cs` | Pure lock-held guess evaluation returning `GuessDecisionResult` + optional `RoundSolveEvent` | Active |
| `GuessEvaluationService.cs` | Acquires/releases `RoomLockHandle`, enqueues `RoundSolveEvent`, and dispatches SignalR caller/host notifications | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only files in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../../.docs/README.md).
