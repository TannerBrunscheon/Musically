# Shelf Index: `Musically.API/Game/Queue`

## Directory Mission
Host-only pre-materialized round queue inspection, playlist search, track swap/add/remove/reorder/shuffle, and song count sizing via lock-free pre-grain track/playlist resolution into `IRoomGrain`.

## File Registry

| File | Purpose | Status |
|---|---|---|
| `QueueOutcomes.cs` | Dispatch records (`QueueMutationDispatch`, `ShrinkFinalizedRoundDispatch`) and pure `QueueOutcomeBuilder` | Active |
| `QueueValidationHelpers.cs` | Pure queue snapshot builders and playlist/slot validation helpers | Active |
| `QueueTrackResolver.cs` | External music provider playlist loader (`ResolvePlaylistAsync`) and in-memory pool search filter (`SearchPoolMatches`) | Active |
| `QueuePlanMutationHelper.cs` | Extracted pure plan-mutation logic (reorder, add/remove, shrink/grow, shuffle, playlist switch) | Active |
| `RoundQueueService.cs` | Layer `3` coordinator executing DB track hydration & external Spotify playlist resolution outside `IRoomGrain` turns | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only files in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../../.docs/README.md).
