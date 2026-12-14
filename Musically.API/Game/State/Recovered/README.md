# Shelf Index: `Musically.API/Game/State/Recovered`

## Directory Mission
Layer `0` domain crash-recovery records under `namespace Musically.API.Game;` consumed by `Gateways/RoomRecoveryService`, `Persistence/RoomState/`, and `Game/Recovery/`.

## File Registry

| File | Purpose | Status |
|---|---|---|
| `RecoveredRoomRecord.cs` | Abandoned room aggregate record with rounds, players, solves, kicked players, and scores | Active |
| `RecoveredRoundRecord.cs` | Recovered song challenge record | Active |
| `RecoveredRoomPlayer.cs` | Recovered player session and cumulative score record | Active |
| `RecoveredRoundSolve.cs` | Recovered per-round target solve record | Active |
| `RecoveredKickedPlayer.cs` | Recovered kicked player ban record | Active |
| `RecoveredRoundPlayerScore.cs` | Recovered per-game-round player score rollup record | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only files in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../../../.docs/README.md).
