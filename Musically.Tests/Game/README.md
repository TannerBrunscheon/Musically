# Shelf Index: `Musically.Tests/Game`

## Directory Mission
Focused unit and integration suites for Orleans `RoomGrain` turns/timers, extracted game engine collaborators, explicit FSM/DAG architectural guards, SignalR hub filters, and pure `Decide*`/`RoomDomainRules` domain logic (`RoomEngineTests.cs` fully retired).

## File Registry

| File | Purpose | Status |
|---|---|---|
| `EngineArchitectureDagTests.cs` | Reflection & IL check enforcing uniform Layers `0..3` (`targetLayer < sourceLayer` or same namespace), `[EngineLayer]` parity, zero unregistered namespaces, zero `Persistence.*`/`Npgsql`/`Orleans.*`/`SignalR`/`Hubs` in Layers `0–2`, zero direct DB/music stores or direct `RecordAndApplyEvent` calls in Layer `3` (`Grains/`), zero `SemaphoreSlim` room locks, zero legacy registries/scanners, zero cycles, and zero `IServiceProvider` locators | Active |
| `IlMutationCallScanner.cs` | Pure BCL IL instruction walker scanning declared and compiler-generated nested methods for direct `RoomRuntimeState.RecordAndApplyEvent` invocations | Active |
| `GrainMutationBoundaryTests.cs` | Pure Layer `1`/`2` unit tests for `GameFlowDecisions.DecideCommitStartedRound`, `RoomCreationRuntimePlanner` `HostJoinedEvent`, and `LifecycleDecisions.DecideJoinPlayer` (including disconnected seat reclaim) | Active |
| `RoomInactivityAndFinishTests.cs` | Uniform `* -> Finished` termination, `SongsPlayed == 0` exclusion, disconnected `Paused` heartbeat freeze, `LastActivityUtc` / `LastHostConnectionLostUtc`, `5m` Buffering song-skip, and `1h`/`3h` inactivity timeouts | Active |
| `RoomPriorCleanupAndEvictionTests.cs` | State-matched prior-room protection (`< 3h` Lobby / `< 1h` Active), proactive `GetActiveHostRoom` / `CloseOpenHostRoom`, `ACTIVE_HOST_ROOM` conflict + `ReplaceAndCreateGameRoom`, bounded `65m`/`3h` expiration, and post-`Finished` grain eviction | Active |
| `RoomStateMachineTests.cs` | Full `7x7` `AllowedTransitions` matrix `[Theory]` and atomic `RoomRuntimeState` transition tests | Active |
| `GameHubExceptionFilterTests.cs` | Unit tests for `InvokeMethodAsync` verbatim translation, `HubException` passthrough, and `OnDisconnectedAsync` logging | Active |
| `GameHubSlice4Tests.cs` | End-to-end SignalR WebSocket round lifecycle test through thin `GameHub` | Active |
| `RoomLifecycleServiceTests.cs` | Lifecycle/join/recovery/roster integration tests + pure `LifecycleDecisions` unit tests | Active |
| `StageDisplayServiceTests.cs` | Stage display token auth/rotation integration test + pure `StageDisplayDecisions` unit tests | Active |
| `RoomOptionsTests.cs` | Live/Lobby options Postgres integration test through `IRoomGrain.UpdateRoomOptionsAsync` + pure `RoomOptionsDecisions` unit tests | Active |
| `RoomModerationServiceTests.cs` | Moderation roster/score-adjustment/kick Postgres tests + pure `ModerationDecisions` unit tests | Active |
| `RoundQueueServiceTests.cs` | Pre-materialized queue Postgres/InMemory tests + pure `QueueOutcomeBuilder` unit tests | Active |
| `GameFlowServiceTests.cs` | Multi-round/song flow, relative scoring, early-end, and cancellation tests + pure `GameFlowDecisions` unit tests | Active |
| `RoomGrainPlaybackTests.cs` | Pause/resume grace/timeout, drift sync, skip transport tests through `RoomGrain` + pure `PlaybackDecisions` unit tests | Active |
| `RoomGrainGuessEvaluationTests.cs` | Zero-DB hot-path, cooldown, concurrency, and byte-budget tests through `RoomGrain` + pure `GuessEvaluationDecisions` unit tests | Active |
| `RoomGrainTickTests.cs` | Multi-room tick isolation, `OrleansStartupRecoveryTask` non-blocking sweep, per-grain `250 ms` timer lifecycle, concurrent guess+pause serialization, and pure `RoomTickDecisions` tests | Active |
| `RoomGrainSummaryAdvanceTests.cs` | Auto-advance hold/cancel/Stage-completion tests through `RoomGrain`, per-grain timer progression, and pure `SummaryTickDecisions` tests | Active |
| `RoomDomainRulesTests.cs` | Pure `RoomDomainRules` group naming, room-code validation, and `CapTopPlayers` roster capping assertions | Active |
| `GameTapeReplayBuilderTests.cs` | Game tape replay builder determinism and round/song projection tests | Active |
| `GoldenReplayV1Tests.cs` | Frozen v1 golden JSON replay fixtures through serializer, snapshot mapper, and replay builder | Active |
| `RoomEventReplayTests.cs` | Causal `RoomEvent` log replay, schema upcaster, and deterministic hydration parity tests | Active |
| `RoomRecoveryServiceTests.cs` | Postgres stale-claim crash recovery, cold-shell hydration, and multi-round hierarchy recovery tests | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only files in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../.docs/README.md).
