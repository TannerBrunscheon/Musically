# Shelf Index: `Musically.API/Game/Queue`

## Directory Mission
Pure Layer `2` (`EngineTier.Feature`) round queue validation, track search filters, plan mutation logic, and outcome builders. Pre-grain track/playlist resolution (`RoundQueueService`, `QueueTrackResolver`) lives in [`Musically.API/Gateways`](../../Gateways/README.md).

## File Registry

| File | Purpose | Status |
|---|---|---|
| `QueueOutcomes.cs` | Dispatch records (`QueueMutationDispatch`, `ShrinkFinalizedRoundDispatch`) and pure `QueueOutcomeBuilder` | Active |
| `QueueValidationHelpers.cs` | Pure queue snapshot builders, in-memory pool search filters (`SearchPoolMatches`), and slot validation helpers | Active |
| `QueuePlanMutationHelper.cs` | Extracted pure plan-mutation logic (reorder, add/remove, shrink/grow, shuffle, playlist switch) | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only files in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../../.docs/README.md).
