# Shelf Index: `Musically.API/Game/Grains`

## Directory Mission
Layer `4` Microsoft Orleans room virtual actors (`RoomGrain`) implementing Layer `0` `IRoomGrain` RPCs with lock-free, FIFO turn-based room execution and per-grain `250 ms` `IGrainTimer` driving gameplay ticks over `#75` `IRoomEventSink`.

## File Registry

| File | Purpose | Status |
|---|---|---|
| `RoomGrain.cs` | Single-file, non-partial Orleans grain entrypoint owning state activation, `250 ms` `IGrainTimer`, and thin `IRoomGrain` dispatch | Active |
| `RoomGrainLifecycleHandler.cs` | Layer `4` grain lifecycle, activation `#75` recovery hydration, membership bind, and finish-game turn handler | Active |
| `RoomGrainRoundHandler.cs` | Layer `4` grain round progression, scoreboard reveal, tick evaluation, and off-turn auto-advance handler | Active |
| `RoomGrainPlaybackHandler.cs` | Layer `4` grain playback synchronization, hot-path guess evaluation, and shared pause/end dispatch handler | Active |
| `RoomGrainEdgeHandler.cs` | Layer `4` Stage display, room options, moderation, and round queue grain turn handler | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only files in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../../.docs/README.md).
