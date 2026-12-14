# Shelf Index: `Musically.API/Game/State`

## Directory Mission
Authoritative room state models (`1` top-level type per file), explicit `7x7` `RoomStateMachine`, and read/projection extension helpers under `namespace Musically.API.Game;`.

## File Registry

| File | Purpose | Status |
|---|---|---|
| `RoomStateMachine.cs` | Explicit `7x7` `AllowedTransitions` table and `CanTransition` / `ValidateTransition` guards | Active |
| `RoomRuntimeState.cs` | Core per-room state container, `SyncLock`, `EventStream`, atomic FSM transitions, `internal set` event-owned setters, clocks, and reveal masks | Active |
| `RoomStateProjections.cs` | `Build*` leaderboard/DTO/sync snapshot, `BuildHostActiveSong`, `BuildRoomQueue`, and score-snapshot extension helpers extracted from `RoomRuntimeState` | Active |
| `RoomScoringExtensions.cs` | `RecomputeAllGameScores` across `Absolute` and `Relative` scoring modes | Active |
| `RoomRoundConfig.cs` | Immutable active song challenge configuration record | Active |
| `RoomRoundPlanState.cs` | Mutable per-game-round playlist and song-count plan state | Active |
| `RoomQueuePlanner.cs` | Pure cross-round non-duplicate queue materialization planner | Active |
| `RoomPlayerState.cs` | Per-player score, connection, and identity state container | Active |
| `RoundSolveRecord.cs` | Current-song solve record (`PublicPlayerId`, rank, solve time, points) | Active |
| `ConnectionRole.cs` | Pure domain participant role enum (`Host`, `Display`, `Player`) | Active |
| `PlayerJoinResult.cs` | Domain join result carrying initial room sync snapshot and caller identity | Active |
| `SelectedTrack.cs` / `StartedRoundRecord.cs` | Domain selected track and started song metadata contracts | Active |
| `RoomMusicSourceMetadata.cs` / `RoomRoundPlanSpec.cs` / `PlayerScoreSnapshotRecord.cs` | Domain room option metadata, round plan spec, and round score snapshot records | Active |
| `Recovered*.cs` | Pure domain crash-recovery state records (`RecoveredRoomRecord`, `RecoveredRoundRecord`, `RecoveredRoomPlayer`, `RecoveredRoundSolve`, `RecoveredKickedPlayer`, `RecoveredRoundPlayerScore`) | Active |
| `RoomRelationalProjection.cs` | Pure post-apply projection payloads emitted to Layer `0` `IRoomEventSink` for async SQL projection | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only files in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../../.docs/README.md).
