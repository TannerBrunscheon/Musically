# Shelf Index: `Musically.API/Gateways`

## Directory Mission
Edge pre-grain I/O gateways and Orleans grain outbound ports bridging transport/HTTP controllers, SignalR hubs, external music providers, and PostgreSQL read/write stores with Layer `3` `IRoomGrain` actors (`RoomGrain`), organized by domain. *(Shallow pass-throughs `GuessEvaluationService` and `RoomModerationService` were removed in Hygiene Sweep 30.)*

## Domain Subfolders

| Folder | Files & Role | Status |
|---|---|---|
| [`Lifecycle/`](Lifecycle/) | `ConnectionPresenceService.cs`, `RoomCreationPlanner.cs`, `RoomGrainStorageGateway.cs`, `RoomLifecycleService.cs`, `RoomMembershipService.cs`, `RoomRecoveryService.cs` — room creation, joins, presence, heartbeats, and crash recovery | Active |
| [`Gameplay/`](Gameplay/) | `GameFlowService.cs`, `PlaybackCoordinator.cs` — track picking, round/song/reveal transitions, playback transport & drift sync | Active |
| [`Queue/`](Queue/) | `QueueTrackResolver.cs`, `RoundQueueService.cs`, `RoundTrackPreparationGateway.cs` — external playlist track resolution and queue mutation coordination | Active |
| [`Edge/`](Edge/) | `RoomReplayService.cs`, `StageDisplayService.cs` — post-game replay assembly and Stage display join/roster coordination | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only items in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../.docs/README.md).
