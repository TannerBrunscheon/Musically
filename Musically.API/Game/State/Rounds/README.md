# Shelf Index: `Musically.API/Game/State/Rounds`

## Directory Mission
Layer `0` per-round, per-song, queue-planning, solve, and score-snapshot domain state models under `namespace Musically.API.Game;`.

## File Registry

| File | Purpose | Status |
|---|---|---|
| `RoomRoundConfig.cs` | Immutable active song challenge configuration record | Active |
| `RoomRoundPlanSpec.cs` | Immutable serializable per-game-round playlist and song-count spec | Active |
| `RoomRoundPlanState.cs` | Mutable per-game-round playlist, queue, and song-count plan state | Active |
| `RoomQueuePlanner.cs` | Pure cross-round non-duplicate queue materialization planner | Active |
| `SelectedTrack.cs` | Domain selected track metadata and playback window record | Active |
| `StartedRoundRecord.cs` | Immutable metadata describing a newly started song challenge | Active |
| `RoundSolveRecord.cs` | Current-song solve record (`PublicPlayerId`, rank, solve time, points) | Active |
| `PlayerScoreSnapshotRecord.cs` | Point-in-time per-player score snapshot for round/moderation projections | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only files in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../../../.docs/README.md).
