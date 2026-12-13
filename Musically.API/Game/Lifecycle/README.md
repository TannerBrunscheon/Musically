# Shelf Index: `Musically.API/Game/Lifecycle`

## Directory Mission
Room creation, host/player join & token recovery, guest session claim linking, paginated lobby rosters, SignalR disconnect cleanup, and explicit game finish (`Decide -> Release Lock -> Dispatch`).

## File Registry

| File | Purpose | Status |
|---|---|---|
| `LifecycleOutcomes.cs` | Outcome unions (`LinkClaimedPlayerOutcome`, `DisconnectOutcome`), dispatch records, and pure `LifecycleDecisions` | Active |
| `RoomCreationPlanner.cs` | Pure creation metadata resolution and per-round queue plan materialization helpers | Active |
| `RoomLifecycleService.cs` | Singleton lifecycle orchestrator injected by `GameHub`, `ProfileController`, `StageDisplayService`, and `RoomEngineService` | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only files in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../../.docs/README.md).
