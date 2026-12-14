# Shelf Index: `Musically.API/Game/Grains`

## Directory Mission
Layer `4` Microsoft Orleans room virtual actors (`RoomGrain`) implementing Layer `0` `IRoomGrain` RPCs with lock-free, FIFO turn-based room execution and per-grain `250 ms` `IGrainTimer` driving gameplay ticks over `#75` `IRoomEventSink`.

## File Registry

| File | Purpose | Status |
|---|---|---|
| `RoomGrain.cs` | Single-threaded room grain implementation with `OnActivateAsync` `#75` hydration, per-grain `IGrainTimer` lifecycle, and Slice 1 lifecycle RPCs | Active |
| `RoomGrain.Gameplay.cs` | Layer `4` grain turn implementations for flow, playback, guess evaluation, non-blocking tick steps, and off-turn auto-advance orchestration | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only files in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../../.docs/README.md).
