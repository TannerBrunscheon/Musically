# Shelf Index: `Musically.Tests/Game`

## Directory Mission
Focused unit and integration suites for Orleans `RoomGrain` turns/timers, extracted game engine collaborators, explicit FSM/DAG architectural guards, SignalR hub filters, and pure `Decide*`/`RoomDomainRules` domain logic (`namespace Musically.Tests.Game;`), organized into domain subfolders mirroring `Musically.API/Game/`.

## Domain Subfolders

| Folder | Suites | Status |
|---|---|---|
| [`Architecture/`](Architecture/) | `EngineArchitectureDagTests.cs`, `GrainMutationBoundaryTests.cs`, `IlMutationCallScanner.cs` | Active |
| [`Events/`](Events/) | `GameTapeReplayBuilderTests.cs`, `GoldenReplayV1Tests.cs`, `RoomEventReplayTests.cs` | Active |
| [`Features/`](Features/) | `DrinkRafflesTests.cs`, `DynamicRoundControlsTests.cs`, `HostUpNextAndReleaseYearTests.cs`, `RoomModerationServiceTests.cs`, `RoundQueueServiceTests.cs`, `StageDisplayServiceTests.cs` | Active |
| [`Grains/`](Grains/) | `RoomGrainGuessEvaluationTests.cs`, `RoomGrainPlaybackTests.cs`, `RoomGrainSummaryAdvanceTests.cs`, `RoomGrainTickTests.cs`, `RoomStateMachineTests.cs` | Active |
| [`Hubs/`](Hubs/) | `GameHubExceptionFilterTests.cs`, `GameHubSlice4Tests.cs` | Active |
| [`Lifecycle/`](Lifecycle/) | `GameFlowServiceTests.cs`, `InMemoryRoomDirectoryTests.cs`, `RoomInactivityAndFinishTests.cs`, `RoomLifecycleServiceTests.cs`, `RoomPriorCleanupAndEvictionTests.cs`, `RoomRecoveryServiceTests.cs` | Active |
| [`Rules/`](Rules/) | `ConfigurableMatchingTests.cs`, `ConfigurablePacingTests.cs`, `ConfigurableRevealsTests.cs`, `ConfigurableScoringTests.cs`, `GameRulesPresetsTests.cs`, `RoomDomainRulesTests.cs`, `RoomOptionsTests.cs` | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only items in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../.docs/README.md).
