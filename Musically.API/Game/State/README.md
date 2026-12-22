# Shelf Index: `Musically.API/Game/State`

## Directory Mission
Authoritative Layer `0` room state models (`1` top-level type per file), explicit `7x7` `RoomStateMachine`, and read/projection extension helpers under `namespace Musically.API.Game;`, organized into [`Players/`](Players/), [`Projections/`](Projections/), and [`Rounds/`](Rounds/).

## File & Folder Registry

| File / Folder | Purpose | Status |
|---|---|---|
| `RoomStateMachine.cs` | Explicit `7x7` `AllowedTransitions` table and `CanTransition` / `ValidateTransition` guards | Active |
| `RoomRuntimeState.cs` | Zero-lock per-room state container (`462`L), `EventStream`, atomic FSM transitions, `internal set` event-owned setters, clocks, and reveal masks | Active |
| [`Players/`](Players/) | `RoomPlayerState.cs`, `ConnectionRole.cs`, `PlayerJoinDirectoryResult.cs`, `PlayerJoinResult.cs` | Active |
| [`Projections/`](Projections/) | `RoomLeaderboardProjections.cs`, `RoomSyncProjections.cs`, `RoomProgressQueries.cs`, `RoomScoringExtensions.cs`, `RoomRelationalProjection.cs` | Active |
| [`Rounds/`](Rounds/) | Per-round/song configs, plans, queue planner, selected/started track records, solve records, and score snapshots (`RoomRoundConfig`, `RoomRoundPlanSpec`, `RoomRoundPlanState`, `RoomQueuePlanner`, `SelectedTrack`, `StartedRoundRecord`, `RoundSolveRecord`, `PlayerScoreSnapshotRecord`) | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only items in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../../.docs/README.md).
