# Shelf Index: `Musically.API/Game/Grains`

## Directory Mission
Microsoft Orleans room virtual actors (`IRoomGrain` / `RoomGrain`) and grain RPC request contracts providing lock-free, FIFO turn-based room execution over `#75` `IRoomEventSink`.

## File Registry

| File | Purpose | Status |
|---|---|---|
| `InitializeCreatedRoomRequest.cs` | Orleans-serializable creation payload passed from `RoomLifecycleService` into `IRoomGrain` | Active |
| `IRoomGrain.cs` | String-keyed (`roomCode`) Orleans grain contract for room lifecycle and gameplay RPCs | Active |
| `RoomGrain.cs` | Single-threaded room grain implementation with `OnActivateAsync` `#75` recovery hydration and ADR 10 turn execution | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only files in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../../.docs/README.md).
