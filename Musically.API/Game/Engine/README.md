# Shelf Index: `Musically.API/Game/Engine`

## Directory Mission
Shared, dependency-free engine kernel primitives (`RoomRegistry`, `RoomLockHandle`, `RoomBroadcaster`, `HostAuthorization`, and connection role bindings) used by all game feature collaborators and `RoomEngineService`.

## File Registry

| File | Purpose | Status |
|---|---|---|
| `ConnectionRole.cs` | Enum classifying a SignalR connection as `Host`, `Display`, or `Player` | Active |
| `ConnectionBinding.cs` | Immutable record binding a connection ID to room code, role, and optional session ID | Active |
| `RoomLockHandle.cs` | Zero-allocation `IAsyncDisposable` guard over `RoomRuntimeState.SyncLock` for explicit pre-I/O release | Active |
| `HostAuthorization.cs` | Centralized constant-time host credential validation (`hostUserId` + `hostToken`) | Active |
| `RoomBroadcaster.cs` | Semantic `IGameClient` group/client wrapper and 20-char chunked reveal dispatcher | Active |
| `RoomRegistry.cs` | Process-local authoritative registry of active rooms, connection bindings, and instance ID | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only files in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../../.docs/README.md).
