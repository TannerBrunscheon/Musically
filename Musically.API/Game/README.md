# Shelf Index: `Musically.API/Game`

> Canonical architectural reference for the Slice 4 Facade-Free Engine DAG, Explicit Layer `0..4` hierarchy (enforced by [`EngineArchitectureDagTests.cs`](../../Musically.Tests/Game/EngineArchitectureDagTests.cs)), and Explicit `7x7` Room Finite State Machine (enforced by [`RoomStateMachine.cs`](./RoomStateMachine.cs) & [`RoomStateMachineTests.cs`](../../Musically.Tests/Game/RoomStateMachineTests.cs)). See [`ADR 8`](../../.docs/architecture/architecture-decisions.md#adr-8-facade-free-engine-collaborators-role-segregated-stores--decide-then-dispatch).

## Directory Mission
Hosts the in-memory room state container, explicit FSM transition table, pure game math/sanitization/matching rules, background tick/solve-persistence hosted services, and feature subfolders organized into an acyclic dependency DAG.

## File Registry

| File / Subfolder | Layer | Purpose | Status |
|---|---|---|---|
| `RoomStateMachine.cs` | 0 | Explicit `7x7` `AllowedTransitions` table and `CanTransition`/`ValidateTransition` guards | Active |
| `RoomRuntimeState.cs` | 0 | Per-room Kernel state container, `SyncLock`, atomic FSM methods, phase predicates, and projections | Active |
| `GuessMatcher.cs` | 0 | Fuzzy/normalized Title and Artist guess matching | Active |
| `RevealScheduleBuilder.cs` | 0 | Dual-target progressive character reveal schedule generator | Active |
| `ScoreCalculator.cs` | 0 | Absolute speed-decay and Relative 1,000-pt round normalization math | Active |
| `TitleSanitizer.cs` | 0 | Track title normalization (remaster/feat suffix stripping) | Active |
| `RoundSolveEvent.cs` | 0 | Immutable queued solve persistence event record | Active |
| `Engine/` | 0 | Shared Kernel (`RoomRegistry`, `RoomLockHandle`, `RoomBroadcaster`, `HostAuthorization`, bindings) | Active |
| `Lifecycle/` | 1 | `RoomLifecycleService` (create, join, recover token, finish game, disconnect) | Active |
| `Flow/` | 2 | `GameFlowService` & `GameFlowDecisions` (round/song progression & reveal completion) | Active |
| `Stage/`, `Options/`, `Moderation/`, `Queue/`, `Playback/`, `Guessing/`, `Recovery/` | 3 | Mutual-isolation feature, playback, guessing, and crash-recovery collaborators | Active |
| `Hosting/` | 3–4 | `SummaryAutoAdvanceService` (Layer 3) and `RoomTickProcessor` (Layer 4) | Active |
| `RoomTickHostedService.cs` | 4 | Background 250ms reveal/summary tick loop + 2s heartbeat/recovery sweep with `Interlocked` guards | Active |
| `RoundPersistenceHostedService.cs` | 0 | Asynchronous batched `Channel<RoundSolveEvent>` PostgreSQL writer (`ISolveEventSink`) | Active |

---

## Acyclic Dependency DAG (Layers `0..4`)

Every dependency in `Musically.API.Game.*` flows strictly downward (`sourceLayer > targetLayer`), with zero cross-peer dependencies across Layer `3` collaborators and zero `IServiceProvider` service locators:

```mermaid
flowchart TD
    Edge["Edge: GameHub / GameHubExceptionFilter"] --> Lifecycle
    Edge --> Flow
    Edge --> Stage
    Edge --> Options
    Edge --> Moderation
    Edge --> Queue
    Edge --> Playback
    Edge --> Guessing

    subgraph L4["Layer 4 — Hosting Orchestration"]
        TickHosted["RoomTickHostedService"]
        TickProc["Hosting / RoomTickProcessor"]
        TickHosted --> TickProc
    end

    subgraph L3["Layer 3 — Independent Feature, Playback, Guessing & Recovery"]
        AutoAdv["Hosting / SummaryAutoAdvanceService"]
        Stage["Stage / StageDisplayService"]
        Options["Options / RoomOptionsService"]
        Moderation["Moderation / RoomModerationService"]
        Queue["Queue / RoundQueueService"]
        Playback["Playback / PlaybackCoordinator"]
        Guessing["Guessing / GuessEvaluationService"]
        Recovery["Recovery / RoomRecoveryService"]
    end

    subgraph L2["Layer 2 — Round & Song Flow"]
        Flow["Flow / GameFlowService"]
    end

    subgraph L1["Layer 1 — Room Lifecycle"]
        Lifecycle["Lifecycle / RoomLifecycleService"]
    end

    subgraph L0["Layer 0 — Kernel & Rules"]
        Kernel["Engine/ (RoomRegistry, RoomLockHandle, RoomBroadcaster, HostAuthorization) + RoomRuntimeState + RoomStateMachine"]
    end

    TickHosted --> Recovery
    TickProc --> AutoAdv
    TickProc --> Playback
    TickProc --> Flow

    AutoAdv --> Flow
    AutoAdv --> Lifecycle
    Playback --> Flow

    Flow --> Lifecycle
    Flow --> Queue
    Flow --> Kernel

    Stage --> Kernel
    Options --> Kernel
    Moderation --> Kernel
    Queue --> Kernel
    Guessing --> Kernel
    Recovery --> Kernel
    Lifecycle --> Kernel
```

### Explicit Namespace -> Layer Table

| Namespace / Type | Layer | Allowed Dependencies | Enforced By |
|---|---|---|---|
| `Musically.API.Game` (except `RoomTickHostedService`), `Musically.API.Game.Engine` | `0` | Layer `0` only | `EngineArchitectureDagTests` |
| `Musically.API.Game.Lifecycle` | `1` | Layer `0` | `EngineArchitectureDagTests` |
| `Musically.API.Game.Flow` | `2` | Layers `0–2` (only `QueueValidationHelpers` data/queue projection from `Queue`) | `EngineArchitectureDagTests` |
| `Musically.API.Game.{Stage, Options, Moderation, Queue, Playback, Guessing, Recovery}` + `SummaryAutoAdvanceService` | `3` | Layers `0–2` + same namespace only (zero sibling Layer 3 edges) | `EngineArchitectureDagTests` |
| `Musically.API.Game.Hosting.RoomTickProcessor` + `RoomTickHostedService` | `4` | Layers `0–3` | `EngineArchitectureDagTests` |

---

## Explicit `7x7` Room Finite State Machine (`RoomStateMachine`)

`RoomRuntimeState.Status` has a `private set` and can only mutate through `RoomStateMachine.ValidateTransition` (except recovery hydration `HydrateRecoveredStatus`/`HydrateRecoveredRound`).

| From \ To | `Lobby` | `Buffering` | `Playing` | `Paused` | `SongSummary` | `RoundSummary` | `Finished` |
|---|---|---|---|---|---|---|---|
| **`Lobby`** | — | `BeginBufferingRound` | — | — | — | — | — |
| **`Buffering`** | — | — | `StartPlaying` | — | `CompleteActiveSong` | `CompleteActiveSong` | `CompleteActiveSong` |
| **`Playing`** | — | — | — | `PausePlayback` | `CompleteActiveSong` | `CompleteActiveSong` | `CompleteActiveSong` |
| **`Paused`** | — | — | `ResumePlayback` | — | `CompleteActiveSong` | `CompleteActiveSong` | `CompleteActiveSong` |
| **`SongSummary`** | — | `BeginBufferingRound` | — | — | — | `CompleteSummaryOnShrink` | `CompleteSummaryOnShrink` |
| **`RoundSummary`** | — | `BeginBufferingRound` | — | — | — | — | `FinishFromSummary` |
| **`Finished`** | — | — | — | — | — | — | — |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only files in this specific directory. For project-wide documentation, consult the Master Floor Map at [`.docs/README.md`](../../.docs/README.md).
