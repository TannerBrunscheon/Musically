# Shelf Index: `Musically.API/Game/Grains`

## Directory Mission
Layer `4` Microsoft Orleans room virtual actors (`RoomGrain`), startup recovery task (`OrleansStartupRecoveryTask`), and cohesive turn handlers implementing Layer `0` `IRoomGrain` RPCs with lock-free FIFO turn execution, per-grain `250 ms` gameplay timers, `2 s` active heartbeat timers, and idle deactivation over `#75` `IRoomEventSink`.

## File Registry

| File | Purpose | Status |
|---|---|---|
| `RoomGrain.cs` | Single-file, non-partial Orleans grain entrypoint owning state activation, `250 ms` tick timer, `2 s` heartbeat timer, idle deactivation, and `IRoomGrain` dispatch | Active |
| `RoomGrainLifecycleHandler.cs` | Layer `4` lifecycle, activation `#75` hydration, abandoned-room recovery, heartbeat persistence, live replay snapshot, and finish-game turn handler | Active |
| `RoomGrainRoundHandler.cs` | Layer `4` grain round progression, scoreboard reveal, tick evaluation, and off-turn auto-advance handler | Active |
| `RoomGrainPlaybackHandler.cs` | Layer `4` grain playback synchronization, hot-path guess evaluation, and shared pause/end dispatch handler | Active |
| `RoomGrainEdgeHandler.cs` | Layer `4` Stage display, room options, moderation, and round queue grain turn handler | Active |
| `OrleansStartupRecoveryTask.cs` | Layer `4` one-shot `IStartupTask` claiming abandoned active rooms and activating their `RoomGrain` instances on silo boot | Active |
| `RoomTickDecisions.cs` | Layer `4` pure `250 ms` grain tick evaluation for reveal schedules, early-end, timeout pause, and round expiry | Active |
| `RoomTickOutcome.cs` | Layer `4` C# 15 `union RoomTickOutcome` (`NoTickAction`, `PauseRoundTickAction`, `RevealCharactersTickAction`, `EndRoundTickAction`) | Active |
| `SummaryTickDecisions.cs` | Layer `4` pure summary hold evaluation, Stage completion gating, and failure timer reset | Active |
| `SummaryTickOutcome.cs` | Layer `4` C# 15 `union SummaryTickOutcome` (`DeferSummaryAction`, `AdvanceRoundSummaryAction`, `FinishGameSummaryAction`) | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only files in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../../.docs/README.md).
