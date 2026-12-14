# Shelf Index: `Musically.API/Game/Engine`

## Directory Mission
Dependency-free Layer `0` engine kernel primitives (`EngineLayer`, `GameTimeProvider`, `IRoomEventSink`, `RoomStateHydration`) free of SignalR, Orleans grain runtime coupling, and persistence dependencies.

## File Registry

| File | Purpose | Status |
|---|---|---|
| `EngineLayer.cs` | Explicit `EngineTier` (`0..3`: `Kernel`, `Shared`, `Feature`, `Host`) enum and `[EngineLayer]` self-documenting tier attribute | Active |
| `GameTimeProvider.cs` | Layer `0` game clock wrapper decoupling test time control from Orleans silo membership clocks | Active |
| `IRoomEventSink.cs` | Layer `0` pure event sink interface (`NoOpRoomEventSink`, `#75` sink) decoupling `RoomRuntimeState` from downstream persistence projectors | Active |
| `RoomStateHydration.cs` | Pure static Layer `0` helpers for grain state snapshot creation, music source hydration, round plans, and host binding | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only files in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../../.docs/README.md).
