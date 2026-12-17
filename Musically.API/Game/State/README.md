# Shelf Index: `Musically.API/Game/State`

## Directory Mission
Authoritative Layer `0` room state models (`1` top-level type per file), explicit `7x7` `RoomStateMachine`, and read/projection extension helpers under `namespace Musically.API.Game;`, organized with the [`Rounds/`](Rounds/) subfolder.

## File & Folder Registry

| File / Folder | Purpose | Status |
|---|---|---|
| `RoomStateMachine.cs` | Explicit `7x7` `AllowedTransitions` table and `CanTransition` / `ValidateTransition` guards | Active |
| `RoomRuntimeState.cs` | Zero-lock per-room state container, `EventStream`, atomic FSM transitions, `internal set` event-owned setters, clocks, and reveal masks | Active |
| `RoomLeaderboardProjections.cs` | `[Layer 0]` leaderboard/scoreboard projections (`BuildTopLeaderboard`, `BuildConnectedPlayersPage`, `BuildPageFromSortedRoster`, `BuildFullSongLeaderboard`, `BuildFullRoundLeaderboard`, `BuildFullGameLeaderboard`, `BuildDualScoreboards`) | Active |
| `RoomSyncProjections.cs` | `[Layer 0]` sync-DTO and persistence-snapshot projections (`BuildRoomOptionsDto`, `BuildSyncSnapshot`, `FinalizeRoundScores`, `BuildPlayerScoreSnapshots`, `BuildRoomQueue`, `BuildHostActiveSong`) | Active |
| `RoomScoringExtensions.cs` | `RecomputeAllGameScores` across `Absolute` and `Relative` scoring modes | Active |
| `RoomRelationalProjection.cs` | Pure post-apply projection payloads emitted to Layer `0` `IRoomEventSink` for async SQL projection | Active |
| `RoomPlayerState.cs` | Per-player score, connection, and identity state container | Active |
| `ConnectionRole.cs` | Pure domain participant role enum (`Host`, `Display`, `Player`) | Active |
| `PlayerJoinDirectoryResult.cs` | Slim directory-join payload (`RoomCode`, caller public ID, caller total score, active player count) feeding single-authority grain hydration | Active |
| `PlayerJoinResult.cs` | Domain join result carrying the hydrated room sync snapshot, active player count, and caller public ID | Active |
| [`Rounds/`](Rounds/) | Per-round/song configs, plans, queue planner, selected/started track records, solve records, and score snapshots (`RoomRoundConfig`, `RoomRoundPlanSpec`, `RoomRoundPlanState`, `RoomQueuePlanner`, `SelectedTrack`, `StartedRoundRecord`, `RoundSolveRecord`, `PlayerScoreSnapshotRecord`) | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only items in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../../.docs/README.md).
