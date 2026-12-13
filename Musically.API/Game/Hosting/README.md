# Shelf Index: `Musically.API/Game/Hosting`

## Directory Mission
Background tick orchestration (`RoomTickProcessor`, Layer 4), summary auto-advance evaluator (`SummaryAutoAdvanceService`, Layer 3), and their pure tick decisions/outcome unions.

## File Registry

| File | Purpose | Status |
|---|---|---|
| `RoomTickOutcome.cs` | C# 15 `union RoomTickOutcome` (`NoTickAction`, `PauseRoundTickAction`, `RevealCharactersTickAction`, `EndRoundTickAction`) | Active |
| `SummaryTickOutcome.cs` | C# 15 `union SummaryTickOutcome` (`DeferSummaryAction`, `AdvanceRoundSummaryAction`, `FinishGameSummaryAction`) | Active |
| `RoomTickDecisions.cs` | Pure 250ms tick evaluation for reveal schedules, early-end, timeout pause, and round expiry | Active |
| `SummaryTickDecisions.cs` | Pure summary hold evaluation, Stage completion gating, and failure timer reset | Active |
| `SummaryAutoAdvanceService.cs` | Layer 3 auto-advance dispatcher coordinating `GameFlowService` and `RoomLifecycleService` | Active |
| `RoomTickProcessor.cs` | Layer 4 per-room concurrent tick fan-out with zero hot-path DB calls | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only files in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../../.docs/README.md).
