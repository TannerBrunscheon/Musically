# Shelf Index: `Musically.API/Game/State`

## Directory Mission
Authoritative Layer `0` room state models (`1` top-level type per file), explicit `7x7` `RoomStateMachine`, and read/projection extension helpers under `namespace Musically.API.Game;`, organized with [`Rounds/`](Rounds/) and [`Recovered/`](Recovered/) subfolders.

## File & Folder Registry

| File / Folder | Purpose | Status |
|---|---|---|
| `RoomStateMachine.cs` | Explicit `7x7` `AllowedTransitions` table and `CanTransition` / `ValidateTransition` guards | Active |
| `RoomRuntimeState.cs` | Zero-lock per-room state container, `EventStream`, atomic FSM transitions, `internal set` event-owned setters, clocks, and reveal masks | Active |
| `RoomStateProjections.cs` | `Build*` leaderboard/DTO/sync snapshot, `BuildHostActiveSong`, `BuildRoomQueue`, roster pagination, and score-snapshot helpers | Active |
| `RoomScoringExtensions.cs` | `RecomputeAllGameScores` across `Absolute` and `Relative` scoring modes | Active |
| `RoomRelationalProjection.cs` | Pure post-apply projection payloads emitted to Layer `0` `IRoomEventSink` for async SQL projection | Active |
| `RoomMusicSourceMetadata.cs` | Initial room music-source, scoring, and per-round plan configuration hydrated on room bind | Active |
| `RoomPlayerState.cs` | Per-player score, connection, and identity state container | Active |
| `ConnectionRole.cs` | Pure domain participant role enum (`Host`, `Display`, `Player`) | Active |
| `PlayerJoinResult.cs` | Domain join result carrying initial room sync snapshot and caller identity | Active |
| [`Rounds/`](Rounds/) | Per-round/song configs, plans, queue planner, selected/started track records, solve records, and score snapshots (`RoomRoundConfig`, `RoomRoundPlanSpec`, `RoomRoundPlanState`, `RoomQueuePlanner`, `SelectedTrack`, `StartedRoundRecord`, `RoundSolveRecord`, `PlayerScoreSnapshotRecord`) | Active |
| [`Recovered/`](Recovered/) | Domain crash-recovery records (`RecoveredRoomRecord`, `RecoveredRoundRecord`, `RecoveredRoomPlayer`, `RecoveredRoundSolve`, `RecoveredKickedPlayer`, `RecoveredRoundPlayerScore`) | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only items in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../../.docs/README.md).
