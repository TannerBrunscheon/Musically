# Shelf Index: `Musically.API/Game/Engine`

## Directory Mission
Shared, dependency-free engine kernel primitives (`RoomRegistry`, `ConnectionBindingRegistry`, `ActiveRoomRegistry`, `RoomBroadcaster`, `HostAuthorization`, `[EngineLayer]`, and Layer `0` `IRoomGrain` RPC contracts) used by all game feature collaborators.

## File Registry

| File | Purpose | Status |
|---|---|---|
| `EngineLayer.cs` | Explicit `EngineTier` (`0..4`) enum and `[EngineLayer]` self-documenting tier attribute | Active |
| `IRoomGrain.cs` | Layer `0` string-keyed (`roomCode`) Orleans grain contract for room lifecycle, gameplay, and tick RPCs | Active |
| `InitializeCreatedRoomRequest.cs` | Orleans-serializable creation payload passed from `RoomLifecycleService` into `IRoomGrain` | Active |
| `GrainGameplayContracts.cs` | Layer `0` Orleans-serializable `StartRoundPreparation` and `GrainTickStepResult` contracts | Active |
| `GrainEdgeContracts.cs` | Layer `0` Orleans-serializable Slice 3 display-join, display-roster, and playlist-commit grain contracts | Active |
| `ConnectionRole.cs` | Enum classifying a SignalR connection as `Host`, `Display`, or `Player` | Active |
| `ConnectionBinding.cs` | Immutable record binding a connection ID to room code, role, and optional session ID | Active |
| `ConnectionBindingRegistry.cs` | Thread-safe connection-to-room binding store for SignalR hubs | Active |
| `ActiveRoomRegistry.cs` | Authoritative registry tracking active room state references on this host | Active |
| `RoomLockHandle.cs` | Legacy `IAsyncDisposable` guard over `RoomRuntimeState.SyncLock` (scheduled for Slice 4 removal) | Active |
| `HostAuthorization.cs` | Centralized constant-time host credential validation (`hostUserId` + `hostToken`) | Active |
| `RoomBroadcaster.cs` | Semantic `IGameClient` group/client wrapper and 20-char chunked reveal dispatcher | Active |
| `RoomRegistry.cs` | Process-local authoritative registry of active rooms, connection bindings, and instance ID | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only files in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../../.docs/README.md).
