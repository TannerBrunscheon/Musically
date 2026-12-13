# Shelf Index: `Musically.API/Game/State`

## Directory Mission
Authoritative room state models (`1` top-level type per file), explicit `7x7` `RoomStateMachine`, and read/projection extension helpers under `namespace Musically.API.Game;`.

## File Registry

| File | Purpose | Status |
|---|---|---|
| `RoomStateMachine.cs` | Explicit `7x7` `AllowedTransitions` table and `CanTransition` / `ValidateTransition` guards | Active |
| `RoomRuntimeState.cs` | Core per-room mutable state, `SyncLock`, atomic FSM transitions, clocks, and reveal masks (`495` lines) | Active |
| `RoomStateProjections.cs` | `Build*` leaderboard/DTO/sync snapshot and score-snapshot extension helpers extracted from `RoomRuntimeState` | Active |
| `RoomRoundConfig.cs` | Immutable active song challenge configuration record | Active |
| `RoomRoundPlanState.cs` | Mutable per-game-round playlist and song-count plan state | Active |
| `RoomQueuePlanner.cs` | Pure cross-round non-duplicate queue materialization planner | Active |
| `RoomPlayerState.cs` | Per-player score, connection, and identity state container | Active |
| `RoundSolveRecord.cs` | Current-song solve record (`PublicPlayerId`, rank, solve time, points) | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only files in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../../.docs/README.md).
