# Shelf Index: `Musically.API/Game/Guessing`

## Directory Mission
Pure Layer `2` (`EngineTier.Feature`) zero-DB hot-path guess matching, cooldown, and scoring decisions (`GuessEvaluationDecisions`) and `GuessOutcome` union. Edge guess routing (`GuessEvaluationService`) lives in [`Musically.API/Gateways`](../../Gateways/README.md).

## File Registry

| File | Purpose | Status |
|---|---|---|
| `GuessOutcome.cs` | C# 15 `union GuessOutcome` (`GuessRejectedOutcome`, `GuessAcceptedOutcome`) | Active |
| `GuessEvaluationDecisions.cs` | Pure grain-turn guess evaluation returning `GuessDecisionResult` and recording causal `PartSolvedEvent` envelopes | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only files in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../../.docs/README.md).
