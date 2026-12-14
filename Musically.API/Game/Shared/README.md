# Shelf Index: `Musically.API/Game/Shared`

## Directory Mission
Pure, dependency-free Layer `1` shared room rules (`Musically.API.Game.Shared`) consumed by Layer `2` flows, Layer `3` feature evaluators, and grain handlers with zero SQL stores, zero Orleans runtime types, and zero SignalR coupling.

## File Registry

| File | Purpose | Status |
|---|---|---|
| `HostAuthorization.cs` | Constant-time host credential validation (`hostUserId` + `hostToken`) | Active |
| `EndRoundTickAction.cs` | Shared outcome payload emitted when an active song transitions to summary or finished | Active |
| `RoundEndTransition.cs` | Pure `TransitionToRoundSummary` transition helper updating round summary state and dual scoreboards | Active |
| `LifecycleOutcomes.cs` | Outcome unions (`LinkClaimedPlayerOutcome`, `DisconnectOutcome`), `FinishGameDispatch`, and pure `LifecycleDecisions` | Active |
| `RoomCreationRuntimePlanner.cs` | Pure in-memory room creation planner constructing `RoomRuntimeState` and recording `RoomCreatedEvent` | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only files in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../../.docs/README.md).
