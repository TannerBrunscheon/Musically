# Shelf Index: `Musically.API/Game/Flow`

## Directory Mission
Layer 2 round/song flow orchestration (`GameFlowService`) and pure progression decisions (`GameFlowDecisions`).

## File Registry

| File | Purpose | Status |
|---|---|---|
| `GameFlowDecisions.cs` | Pure decide transitions for round start prep, Stage reveal completion, scoreboards, and round completion delegation | Active |
| `GameFlowService.cs` | Layer 2 collaborator orchestrating `StartNextRound`/`StartNextSong` (read-only track selection + playback resolution) and reveal completion | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only files in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../../.docs/README.md).
