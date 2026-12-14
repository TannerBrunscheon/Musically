# Shelf Index: `Musically.API/Game/Grains`

## Directory Mission
Layer `3` (`EngineTier.Host`) Microsoft Orleans room virtual actors (`RoomGrain`), startup recovery task (`OrleansStartupRecoveryTask`), grain RPC contracts (`IRoomGrain`), active grain index (`ActiveRoomRegistry`), outbound gateway ports (`GrainGatewayPorts`), and cohesive turn handlers with lock-free FIFO turn execution, per-grain `250 ms` gameplay timers, `2 s` active heartbeat timers, and idle deactivation over `#75` `IRoomEventSink`.

## File Registry

| File | Purpose | Status |
|---|---|---|
| `IRoomGrain.cs` | Layer `3` string-keyed (`roomCode`) Orleans grain contract for room lifecycle, gameplay, edge, recovery, heartbeat, and replay RPCs | Active |
| `ActiveRoomRegistry.cs` | Lightweight index of active room codes, host owner ID, and `#75` `IRoomEventSink` | Active |
| `GrainGatewayPorts.cs` | Outbound ports (`IRoundTrackPreparationGateway`, `IRoomHeartbeatGateway`, `IRoomEventReaderGateway`, `IRoomRecoveryTrigger`) implemented by Edge `Gateways/` | Active |
| `GrainGameplayContracts.cs` | Orleans-serializable `GrainTickStepResult` outcome returned from `RunTickStepAsync` | Active |
| `GrainEdgeContracts.cs` | Orleans-serializable Stage join, display-roster page, and playlist-commit grain contracts | Active |
| `GrainRecoveryAndReplayContracts.cs` | Orleans-serializable live replay contracts (`GrainReplayEnvelopeDto`, `GrainLiveReplayOutcome`) and test-only `IRoomRuntimeObserver` | Active |
| `InitializeCreatedRoomRequest.cs` | Orleans-serializable room initialization payload sent from `RoomLifecycleService` into `IRoomGrain` | Active |
| `RoomGrain.cs` | Single-file, non-partial Orleans grain entrypoint owning state activation, `250 ms` tick timer, `2 s` heartbeat timer, idle deactivation, and `IRoomGrain` dispatch | Active |
| `RoomGrainLifecycleHandler.cs` | Layer `3` lifecycle, activation `#75` hydration, abandoned-room recovery, heartbeat publishing, live replay snapshot, and finish-game turn handler | Active |
| `RoomGrainRoundHandler.cs` | Layer `3` grain round progression, scoreboard reveal, tick evaluation dispatch, and off-turn auto-advance handler | Active |
| `RoomGrainPlaybackHandler.cs` | Layer `3` grain playback synchronization, hot-path guess evaluation, and shared pause/end dispatch handler | Active |
| `RoomGrainEdgeHandler.cs` | Layer `3` Stage display, room options, moderation, and round queue grain turn handler | Active |
| `OrleansStartupRecoveryTask.cs` | Layer `3` one-shot `IStartupTask` delegating abandoned-room startup recovery through `IRoomRecoveryTrigger` | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only files in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../../.docs/README.md).
