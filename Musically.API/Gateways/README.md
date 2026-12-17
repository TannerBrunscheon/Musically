# Shelf Index: `Musically.API/Gateways`

## Directory Mission
Edge Pre-Grain I/O Gateways and Orleans Grain Outbound Ports bridging transport/HTTP controllers, SignalR hubs, external music providers, and PostgreSQL read/write stores with Layer `3` `IRoomGrain` actors (`RoomGrain`) outside Layer `0–3` pure engine rules.

## File Registry

| File | Role | Status |
|---|---|---|
| `RoundTrackPreparationGateway.cs` | Implements Layer `3` `IRoundTrackPreparationGateway`: picks tracks from `IRoundStore` and resolves playback externally before `CommitStartedRoundAsync` | Active |
| `RoomGrainStorageGateway.cs` | Implements Layer `3` `IRoomHeartbeatGateway` & `IRoomEventReaderGateway` over `IRoomLifecycleStore` and `IRoomEventStore` | Active |
| `ConnectionPresenceService.cs` | Tracks SignalR connection bindings (`ConnectionBindingRegistry`) and routes disconnects to `IRoomGrain` | Active |
| `RoomCreationPlanner.cs` | Edge planner validating/resolving per-round music playlists and constructing `CreateRoomHierarchyOptions` | Active |
| `RoomLifecycleService.cs` | Edge coordinator handling proactive active-room lookup/close, state-matched prior-room cleanup/`ACTIVE_HOST_ROOM` conflict guard, room creation, and game finish dispatch | Active |
| `RoomMembershipService.cs` | Edge coordinator handling host/player joins, host token recovery, live/persisted lobby rosters, and player-claim linking across active grains | Active |
| `GameFlowService.cs` | Edge coordinator picking tracks, resolving playback URLs, and calling `IRoomGrain` for round/song/reveal transitions | Active |
| `QueueTrackResolver.cs` | Edge music provider playlist resolver mapping external tracks into Layer `0` `SelectedTrack` instances | Active |
| `RoundQueueService.cs` | Edge coordinator pre-resolving playlist tracks externally before committing queue mutations inside `RoomGrain` | Active |
| `StageDisplayService.cs` | Edge coordinator for Stage display joins (connection-presence unbind) and paginated display player rosters with outcome-to-error translation | Active |
| `RoomModerationService.cs` | Edge coordinator forwarding roster pagination, score overrides, and player kicks into `IRoomGrain` | Active |
| `PlaybackCoordinator.cs` | Edge coordinator forwarding playback confirmation, pause, resume, skip, and drift sync to `IRoomGrain` | Active |
| `GuessEvaluationService.cs` | Edge hot-path coordinator routing guesses to `IRoomGrain.SubmitGuessAsync` | Active |
| `RoomRecoveryService.cs` | Edge bounded (`65m` active / `3h` lobby) abandoned-room startup recovery coordinator implementing Layer `3` `IRoomRecoveryTrigger` (claim lease + wake fan-out) | Active |
| `RoomReplayService.cs` | Edge post-game Game Tape Replay coordinator assembling `GameTapeReplayDto` from active grains or persisted event streams | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only files in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../.docs/README.md).
