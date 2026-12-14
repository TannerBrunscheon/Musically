# Shelf Index: `Musically.API/Game/Engine`

## Directory Mission
Shared, dependency-free Layer `0` engine kernel primitives (`ActiveRoomRegistry`, `ConnectionBindingRegistry`, `RoomBroadcaster`, `HostAuthorization`, `RoomStateHydration`, `[EngineLayer]`, and Layer `0` `IRoomGrain` contracts) used by all game feature coordinators and grain handlers.

## File Registry

| File | Purpose | Status |
|---|---|---|
| `EngineLayer.cs` | Explicit `EngineTier` (`0..4`) enum and `[EngineLayer]` self-documenting tier attribute | Active |
| `GameTimeProvider.cs` | Layer `0` game clock wrapper decoupling test time control from Orleans silo membership clocks | Active |
| `IRoomGrain.cs` | Layer `0` string-keyed (`roomCode`) Orleans grain contract for room lifecycle, gameplay, edge, recovery, heartbeat, and replay RPCs | Active |
| `IRoomEventSink.cs` | Layer `0` pure event sink interface decoupling `RoomRuntimeState` from downstream persistence projectors | Active |
| `InitializeCreatedRoomRequest.cs` | Orleans-serializable creation payload passed from `RoomLifecycleService` into `IRoomGrain` | Active |
| `GrainGameplayContracts.cs` | Layer `0` Orleans-serializable `StartRoundPreparation` and `GrainTickStepResult` contracts | Active |
| `GrainEdgeContracts.cs` | Layer `0` Orleans-serializable Slice 3 display-join, display-roster, and playlist-commit grain contracts | Active |
| `GrainRecoveryAndReplayContracts.cs` | Layer `0` Orleans-serializable replay stream contracts and test-only `IRoomRuntimeObserver` hook | Active |
| `RoomStateHydration.cs` | Pure static Layer `0` helpers for grain state snapshot creation, music source hydration, round plans, and host binding | Active |
| `ConnectionRole.cs` | Enum classifying a SignalR connection as `Host`, `Display`, or `Player` | Active |
| `ConnectionBinding.cs` | Immutable record binding a connection ID to room code, role, and optional session ID | Active |
| `ConnectionBindingRegistry.cs` | Thread-safe connection-to-room binding store for SignalR hubs | Active |
| `ActiveRoomRegistry.cs` | Authoritative lightweight index of active room codes, host owner ID, and `#75` `IRoomEventSink` | Active |
| `HostAuthorization.cs` | Centralized constant-time host credential validation (`hostUserId` + `hostToken`) | Active |
| `RoomBroadcaster.cs` | Semantic `IGameClient` group/client wrapper and 20-char chunked reveal dispatcher | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only files in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../../.docs/README.md).
