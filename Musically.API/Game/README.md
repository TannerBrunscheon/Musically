# Shelf Index: `Musically.API/Game`

> Canonical architectural reference for the Slice 4 Facade-Free Engine DAG, Explicit Layer `0..4` hierarchy (enforced by [`EngineArchitectureDagTests.cs`](../../Musically.Tests/Game/EngineArchitectureDagTests.cs)), and Explicit `7x7` Room Finite State Machine (enforced by [`RoomStateMachine.cs`](./State/RoomStateMachine.cs) & [`RoomStateMachineTests.cs`](../../Musically.Tests/Game/RoomStateMachineTests.cs)). See [`ADR 8`](../../.docs/architecture/architecture-decisions.md#adr-8-facade-free-engine-collaborators-role-segregated-stores--decide-then-dispatch).

## Directory Mission
Hosts the in-memory room state container, explicit FSM transition table, pure game math/sanitization/matching rules, background tick/solve-persistence hosted services, and feature subfolders organized into an acyclic dependency DAG.

## File Registry

| File / Subfolder | Layer | Purpose | Status |
|---|---|---|---|
| [`State/`](State/) | 0 | `RoomStateMachine`, slim `RoomRuntimeState`, `RoomStateProjections`, and 1-type-per-file room/player/plan models | Active |
| [`Events/`](Events/) | 0 | Immutable `RoomEvent` log, `RoomEventEnvelope`, `RoomEventReducer` / `Apply`, `RoomEventStream.Replay`, and `GameTapeReplayBuilder` | Active |
| [`Rules/`](Rules/) | 0 | Pure `GuessMatcher`, `RevealScheduleBuilder`, `ScoreCalculator`, and `TitleSanitizer` | Active |
| [`Engine/`](Engine/) | 0 | Shared Kernel (`EngineLayer`, `IRoomGrain`, `InitializeCreatedRoomRequest`, `GrainGameplayContracts`, `GrainEdgeContracts`, `RoomRegistry`, `ConnectionBindingRegistry`, `ActiveRoomRegistry`, `RoomBroadcaster`, `HostAuthorization`) | Active |
| [`Lifecycle/`](Lifecycle/) | 1 | `RoomLifecycleService` (create, finish game), `RoomMembershipService` (join, recover token, roster, session claim), `ConnectionPresenceService` (disconnect, unbind) | Active |
| [`Flow/`](Flow/) | 2 | `GameFlowService` & `GameFlowDecisions` (round/song progression & reveal completion) | Active |
| `Stage/`, `Options/`, `Moderation/`, `Queue/`, `Playback/`, `Guessing/`, `Recovery/`, `Replay/` | 3 | Mutual-isolation feature, playback, guessing, crash-recovery, and post-game replay collaborators | Active |
| [`Hosting/`](Hosting/) | 0 / 3 / 4 | `RoundSolveEvent`, `RoomEventPersistenceHostedService` & `RoundPersistenceHostedService` (0), `SummaryAutoAdvanceService` (3), `RoomTickProcessor` & `RoomTickHostedService` (4) | Active |
| [`Grains/`](Grains/) | 4 | `RoomGrain` & focused Layer `4` handlers (`RoomGrainLifecycleHandler`, `RoomGrainRoundHandler`, `RoomGrainPlaybackHandler`, `RoomGrainEdgeHandler`) implementing Layer `0` `IRoomGrain` (ADR 10) | Active |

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

    subgraph L4["Layer 4 — Hosting & Orleans Grains"]
        TickHosted["RoomTickHostedService"]
        TickProc["Hosting / RoomTickProcessor"]
        Grains["Grains / RoomGrain (IRoomGrain)"]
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
        Replay["Replay / RoomReplayService"]
    end

    subgraph L2["Layer 2 — Round & Song Flow"]
        Flow["Flow / GameFlowService"]
    end

    subgraph L1["Layer 1 — Room Lifecycle, Membership & Presence"]
        Lifecycle["Lifecycle / RoomLifecycleService, RoomMembershipService & ConnectionPresenceService"]
    end

    subgraph L0["Layer 0 — Kernel, State, Events & Rules"]
        Kernel["Engine/ + State/ + Events/ + Rules/"]
    end

    TickHosted --> Recovery
    TickProc --> AutoAdv
    TickProc --> Playback
    TickProc --> Flow

    AutoAdv --> Flow
    AutoAdv --> Lifecycle
    Playback --> Flow

    Flow --> Lifecycle
    Flow --> Kernel

    Stage --> Kernel
    Options --> Kernel
    Moderation --> Kernel
    Queue --> Kernel
    Guessing --> Kernel
    Recovery --> Kernel
    Replay --> Kernel
    Lifecycle --> Kernel
```

### Explicit Namespace -> Layer Table

| Namespace / Type | Layer | Allowed Dependencies | Enforced By |
|---|---|---|---|
| `Musically.API.Game`, `Musically.API.Game.Engine`, `Musically.API.Game.Events` | `0` | Layer `0` only | `EngineArchitectureDagTests` |
| `Musically.API.Game.Lifecycle` | `1` | Layer `0` | `EngineArchitectureDagTests` |
| `Musically.API.Game.Flow` | `2` | Layers `0–2` | `EngineArchitectureDagTests` |
| `Musically.API.Game.{Stage, Options, Moderation, Queue, Playback, Guessing, Recovery, Replay}` + `SummaryAutoAdvanceService` | `3` | Layers `0–2` + same namespace only (zero sibling Layer 3 edges) | `EngineArchitectureDagTests` |
| `Musically.API.Game.Hosting.RoomTickProcessor` + `RoomTickHostedService`, `Musically.API.Game.Grains` | `4` | Layers `0–3` | `EngineArchitectureDagTests` |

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
