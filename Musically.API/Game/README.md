# Shelf Index: `Musically.API/Game`

> Canonical architectural reference for the Facade-Free Orleans Engine DAG (`IRoomGrain`), Explicit Layer `0..4` hierarchy (enforced by [`EngineArchitectureDagTests.cs`](../../Musically.Tests/Game/EngineArchitectureDagTests.cs)), and Explicit `7x7` Room Finite State Machine (enforced by [`RoomStateMachine.cs`](./State/RoomStateMachine.cs) & [`RoomStateMachineTests.cs`](../../Musically.Tests/Game/RoomStateMachineTests.cs)). See [`ADR 8`](../../.docs/architecture/architecture-decisions.md#adr-8-facade-free-engine-collaborators-role-segregated-stores--decide-then-dispatch) and [`ADR 10`](../../.docs/architecture/architecture-decisions.md#adr-10-single-threaded-orleans-room-grains-iroomgrain-over-75-event-log-sink).

## Directory Mission
Hosts the single-threaded Orleans `RoomGrain` actor handlers, in-memory room state container, explicit FSM transition table, pure game math/sanitization/matching rules, async persistence sinks, and stateless coordinators organized into an acyclic dependency DAG.

## File Registry

| File / Subfolder | Layer | Purpose | Status |
|---|---|---|---|
| [`State/`](State/) | 0 | `RoomStateMachine`, slim zero-lock `RoomRuntimeState`, `RoomRelationalProjection`, domain track/plan/recovery records, and `RoomStateProjections` | Active |
| [`Events/`](Events/) | 0 | Immutable `RoomEvent` log, `RoomEventEnvelope`, `RoomEventReducer` / `Apply`, `RoomEventStream.Replay`, and `GameTapeReplayBuilder` | Active |
| [`Rules/`](Rules/) | 0 | Pure `GuessMatcher`, `RevealScheduleBuilder`, `ScoreCalculator`, `TitleSanitizer`, and `RoomDomainRules` | Active |
| [`Engine/`](Engine/) | 0 | Shared Kernel (`EngineLayer`, `IRoomGrain`, `IRoomEventSink`, `Grain*Contracts`, `ActiveRoomRegistry`, `RoomStateHydration`) | Active |
| [`Shared/`](Shared/) | 1 | Shared pure room rules (`HostAuthorization`, `RoundEndTransition`, `EndRoundTickAction`, `LifecycleDecisions`, `RoomCreationRuntimePlanner`) | Active |
| [`Lifecycle/`](Lifecycle/) | 1 | `RoomLifecycleService` (create, finish game), `RoomMembershipService` (join, recover token, roster, session claim), `ConnectionPresenceService` (disconnect, unbind), `RoomCreationPlanner` | Active |
| [`Flow/`](Flow/) | 2 | `GameFlowService` & `GameFlowDecisions` (round/song progression & reveal completion) | Active |
| `Stage/`, `Options/`, `Moderation/`, `Queue/`, `Playback/`, `Guessing/`, `Recovery/`, `Replay/` | 3 | Mutual-isolation feature, playback, guessing, startup crash-recovery, and post-game replay coordinators | Active |
| [`Grains/`](Grains/) | 4 | `RoomGrain`, `OrleansStartupRecoveryTask`, focused grain turn handlers, and grain tick evaluators (`RoomTickDecisions`, `SummaryTickDecisions`) | Active |

---

## Acyclic Dependency DAG (Layers `0..4`)

Every dependency in `Musically.API.Game.*` carries explicit `[EngineLayer(...)]` + `[Layer N]` metadata and enforces the uniform Layer `1–4` rule (`targetLayer < sourceLayer` or same namespace — zero cross-namespace sibling dependencies at any layer), zero `SemaphoreSlim` room locks outside Layer `0` DB batch sinks, and zero `IServiceProvider` service locators:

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
    Edge --> Grains["Grains / IRoomGrain"]

    subgraph L4["Layer 4 — Orleans RoomGrains & Tick Evaluators"]
        StartupTask["Grains / OrleansStartupRecoveryTask"]
        RoomGrain["Grains / RoomGrain + *Handlers"]
        TickDec["Grains / RoomTickDecisions & SummaryTickDecisions"]
    end

    subgraph L3["Layer 3 — Stateless Coordinators & Recovery/Replay"]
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

    subgraph L1["Layer 1 — Shared Pure Rules & Lifecycle Coordinators"]
        Shared["Shared / HostAuth, RoundEndTransition & LifecycleDecisions"]
        Lifecycle["Lifecycle / RoomLifecycleService, RoomMembershipService & ConnectionPresenceService"]
    end

    subgraph L0["Layer 0 — Kernel, State, Events & Rules"]
        Kernel["Engine/ + State/ + Events/ + Rules/"]
    end

    StartupTask --> Recovery
    RoomGrain --> TickDec
    RoomGrain --> Recovery
    RoomGrain --> Playback
    RoomGrain --> Guessing
    RoomGrain --> Stage
    RoomGrain --> Options
    RoomGrain --> Moderation
    RoomGrain --> Queue
    RoomGrain --> Flow
    RoomGrain --> Lifecycle
    RoomGrain --> Kernel

    Flow --> Kernel
    Stage --> Lifecycle
    Stage --> Kernel
    Options --> Kernel
    Moderation --> Kernel
    Queue --> Kernel
    Playback --> Kernel
    Guessing --> Kernel
    Recovery --> Kernel
    Replay --> Kernel
    Lifecycle --> Kernel
```

### Explicit Namespace -> Layer Table

| Namespace / Type | Layer | Allowed Dependencies | Enforced By |
|---|---|---|---|
| `Musically.API.Game`, `Musically.API.Game.Engine`, `Musically.API.Game.Events`, `Musically.API.Game.Rules` | `0` | Layer `0` only | `EngineArchitectureDagTests` |
| `Musically.API.Game.Shared`, `Musically.API.Game.Lifecycle` | `1` | Layer `0` + same namespace | `EngineArchitectureDagTests` |
| `Musically.API.Game.Flow` | `2` | Layers `0–1` + same namespace | `EngineArchitectureDagTests` |
| `Musically.API.Game.{Stage, Options, Moderation, Queue, Playback, Guessing, Recovery, Replay}` | `3` | Layers `0–2` + same namespace (zero cross-namespace sibling edges) | `EngineArchitectureDagTests` |
| `Musically.API.Game.Grains` | `4` | Layers `0–3` + same namespace | `EngineArchitectureDagTests` |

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
