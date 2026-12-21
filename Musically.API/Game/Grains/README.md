# Shelf Index: `Musically.API/Game/Grains`

## Directory Mission
Layer `3` (`EngineTier.Host`) Microsoft Orleans room virtual actors (`RoomGrain` + partials + turn handlers), startup recovery task (`OrleansStartupRecoveryTask`), grain RPC contracts (`Contracts/`), and active grain index (`ActiveRoomRegistry`).

## File & Folder Registry

| File / Folder | Purpose | Status |
|---|---|---|
| `ActiveRoomRegistry.cs` | Lightweight index of active room codes, host owner ID, and `#75` `IRoomEventSink` | Active |
| `OrleansStartupRecoveryTask.cs` | Layer `3` one-shot `IStartupTask` delegating abandoned-room startup recovery through `IRoomRecoveryTrigger` | Active |
| [`Contracts/`](Contracts/) | `IRoomGrain.cs`, `GrainGatewayPorts.cs`, `GrainGameplayContracts.cs`, `GrainEdgeContracts.cs`, `GrainRecoveryAndReplayContracts.cs`, `InitializeCreatedRoomRequest.cs` | Active |
| [`RoomGrain/`](RoomGrain/) | `RoomGrain.cs` (`498`L), `RoomGrain.Raffles.cs`, `RoomGrainLifecycleHandler.cs`, `RoomGrainRoundHandler.cs`, `RoomGrainPlaybackHandler.cs`, `RoomGrainEdgeHandler.cs`, `RoomGrainRaffleHandler.cs` | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only items in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../../.docs/README.md).
