# Shelf Index: `Musically.API/Game/Flow`

## Directory Mission
Layer 2 round/song flow orchestration (`GameFlowService`), pure state transitions (`GameFlowDecisions`), and tick-completion union outcomes.

## File Registry

| File | Purpose | Status |
|---|---|---|
| `EndRoundTickAction.cs` | Outcome record carrying ended round summary, Top-15 leaderboard, and score snapshots | Active |
| `GameFlowDecisions.cs` | Pure decide transitions for round start prep, `TransitionToRoundSummary`, Stage reveal completion, and scoreboards | Active |
| `GameFlowService.cs` | Layer 2 collaborator orchestrating `StartNextRound`/`StartNextSong` (read-only track selection + playback resolution) and reveal completion | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only files in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../../.docs/README.md).
