# Shelf Index: `Musically.API/Game`

> Canonical architectural reference for the 4-Layer Pure N-Level Kernel (`0..3`) & Storage/Flow Separation (`ADR 11`), Orleans Room Virtual Actors (`IRoomGrain`), Explicit Layer `0..3` hierarchy (enforced by [`EngineArchitectureDagTests.cs`](../../Musically.Tests/Game/Architecture/EngineArchitectureDagTests.cs)), and Explicit `7x7` Room Finite State Machine (enforced by [`RoomStateMachine.cs`](./State/RoomStateMachine.cs) & [`RoomStateMachineTests.cs`](../../Musically.Tests/Game/Grains/RoomStateMachineTests.cs)). See [`ADR 8`](../../.docs/architecture/architecture-decisions.md#adr-8-facade-free-engine-collaborators-role-segregated-stores--decide-then-dispatch) and [`ADR 10`](../../.docs/architecture/architecture-decisions.md#adr-10-single-threaded-orleans-room-grains-iroomgrain-over-75-event-log-sink).

## Directory Mission
Hosts the 4-layer pure engine kernel (`0..3`) cleanly separated from Edge `Gateways/` and `Persistence/`:
- **Layer `0` (`Kernel`)**: Pure in-memory room state, FSM, causal `RoomEvent` log + reducer/replay, scoring/matching math rules, and `IRoomEventSink`.
- **Layer `1` (`Shared`)**: Pure shared multi-feature room primitives (`HostAuthorization`, `RoundEndTransition`, `LifecycleDecisions`, `RoomCreationRuntimePlanner`, `StartRoundPreparation`).
- **Layer `2` (`Feature`)**: Pure, mutually isolated feature `Decide*` evaluators (`Flow/`, `Tick/`, `Stage/`, `Options/`, `Moderation/`, `Queue/`, `Playback/`, `Guessing/`, `Recovery/`, `Replay/`) with zero SQL/Orleans/SignalR dependencies.
- **Layer `3` (`Host`)**: Microsoft Orleans `RoomGrain` actors, grain contracts (`IRoomGrain`), outbound gateway ports (`GrainGatewayPorts`), and turn handlers (`Grains/`).

## File Registry

| File / Subfolder | Layer | Purpose | Status |
|---|---|---|---|
| [`State/`](State/) | `0` | `RoomStateMachine`, slim zero-lock `RoomRuntimeState` (`462`L), [`Players/`](State/Players/), [`Projections/`](State/Projections/) (`RoomLeaderboardProjections`, `RoomSyncProjections`, `RoomProgressQueries`, `RoomScoringExtensions`, `RoomRelationalProjection`), and [`Rounds/`](State/Rounds/) | Active |
| [`Events/`](Events/) | `0` | Immutable `RoomEvent` log, `RoomEventEnvelope`, `RoomEventReducer` / `Apply`, `RoomEventStream.Replay`, domain subfolders (`Control/`, `Gameplay/`, `Lifecycle/`, `Raffles/`, `Replay/`), and `Snapshots/` (`RoomSnapshotModels`, `RoomSnapshotMapper`) | Active |
| [`Rules/`](Rules/) | `0` | Pure `GuessMatcher`, `RevealScheduleBuilder`, `ScoreCalculator`, `TitleSanitizer`, `RoomDomainRules`, and `RoomOptionsNormalizer` | Active |
| [`Engine/`](Engine/) | `0` | `EngineLayer` (`0..3`), `GameTimeProvider`, `IRoomEventSink`, and `RoomStateHydration` | Active |
| [`Shared/`](Shared/) | `1` | Shared pure room rules (`HostAuthorization`, `RoundEndTransition`, `EndRoundTickAction`, `LifecycleDecisions`, `RoomCreationRuntimePlanner`, `StartRoundPreparation`) | Active |
| [`Flow/`](Flow/), [`Tick/`](Tick/), `Stage/`, `Options/`, `Moderation/`, [`Queue/`](Queue/), `Playback/`, [`Guessing/`](Guessing/), `Raffles/`, `Recovery/`, `Replay/` | `2` | Pure, mutually isolated feature & tick evaluators and outcomes (zero SQL/SignalR/Orleans) | Active |
| [`Grains/`](Grains/) | `3` | `RoomGrain/` (`RoomGrain` + partials + handlers), `Contracts/` (`IRoomGrain`, `GrainGatewayPorts`), `ActiveRoomRegistry`, and `OrleansStartupRecoveryTask` | Active |
| [`../Gateways/`](../Gateways/README.md) | `Edge` | Pre-grain I/O coordinators, playlist/playback resolvers, and `Layer 3` gateway implementations | Active |

---

## Acyclic Dependency DAG (Layers `0..3`)

Every dependency in `Musically.API.Game.*` carries explicit `[EngineLayer(...)]` + `[Layer N]` metadata and enforces the uniform Layer `1–3` rule (`targetLayer < sourceLayer` or same namespace — zero cross-namespace sibling dependencies at any layer), zero `SemaphoreSlim` room locks outside Layer `0` DB batch sinks, and zero `IServiceProvider` service locators:

```mermaid
flowchart TD
    Edge["Edge: Hubs / Controllers / Gateways/"] --> Grains["L3: Grains / IRoomGrain + RoomGrain"]
    Grains -.-> Ports["L3 Outbound Ports: GrainGatewayPorts"]
    Gateways["Edge: Gateways/"] -. implements .-> Ports

    subgraph L3["Layer 3 — Orleans RoomGrains & Actors"]
        Grains["Grains / RoomGrain + *Handlers + OrleansStartupRecoveryTask"]
    end

    subgraph L2["Layer 2 — Pure Mutually Isolated Feature & Tick Evaluators"]
        Flow["Flow / GameFlowDecisions"]
        Tick["Tick / RoomTickDecisions & SummaryTickDecisions"]
        Features["Stage / Options / Moderation / Queue / Playback / Guessing / Recovery / Replay"]
    end

    subgraph L1["Layer 1 — Shared Pure Room Rules"]
        Shared["Shared / HostAuth, RoundEndTransition, LifecycleDecisions, RoomCreationRuntimePlanner, StartRoundPreparation"]
    end

    subgraph L0["Layer 0 — Pure Kernel, State, Events & Rules"]
        Kernel["State/ + Events/ + Rules/ + Engine/"]
    end

    Grains --> Flow
    Grains --> Tick
    Grains --> Features
    Grains --> Shared
    Grains --> Kernel

    Flow --> Shared
    Flow --> Kernel
    Tick --> Shared
    Tick --> Kernel
    Features --> Shared
    Features --> Kernel

    Shared --> Kernel
```

### Explicit Namespace -> Layer Table

| Namespace / Type | Layer | Allowed Dependencies | Enforced By |
|---|---|---|---|
| `Musically.API.Game`, `Musically.API.Game.Engine`, `Musically.API.Game.Events`, `Musically.API.Game.Rules` | `0` | Layer `0` only | `EngineArchitectureDagTests` |
| `Musically.API.Game.Shared` | `1` | Layer `0` + same namespace | `EngineArchitectureDagTests` |
| `Musically.API.Game.{Flow, Tick, Stage, Options, Moderation, Queue, Playback, Guessing, Raffles, Recovery, Replay}` | `2` | Layers `0–1` + same namespace (zero cross-namespace sibling edges) | `EngineArchitectureDagTests` |
| `Musically.API.Game.Grains` | `3` | Layers `0–2` + same namespace | `EngineArchitectureDagTests` |

### End-to-End Layer Call Walkthroughs

Full `L0`–`L3` + Edge Shell rules, sequence diagrams (`SubmitGuess`, `UpdateRoundPlaylist`, `250 ms` `AutoAdvance`, and `RoomEvent` projection/recovery), and the contributor placement guide live in [`.docs/architecture/engine-layers.md`](../../.docs/architecture/engine-layers.md).

---

## Explicit `7x7` Room Finite State Machine (`RoomStateMachine`)

`RoomRuntimeState.Status` has a `private set` and can only mutate through `RoomStateMachine.ValidateTransition` (except recovery hydration `HydrateRecoveredStatus`/`HydrateRecoveredRound`).

| From \ To | `Lobby` | `Buffering` | `Playing` | `Paused` | `SongSummary` | `RoundSummary` | `Finished` |
|---|---|---|---|---|---|---|---|
| **`Lobby`** | — | `BeginBufferingRound` | — | — | — | — | `FinishGame` |
| **`Buffering`** | — | — | `StartPlaying` | — | `CompleteActiveSong` | `CompleteActiveSong` | `CompleteActiveSong` / `FinishGame` |
| **`Playing`** | — | — | — | `PausePlayback` | `CompleteActiveSong` | `CompleteActiveSong` | `CompleteActiveSong` / `FinishGame` |
| **`Paused`** | — | — | `ResumePlayback` | — | `CompleteActiveSong` | `CompleteActiveSong` | `CompleteActiveSong` / `FinishGame` |
| **`SongSummary`** | — | `BeginBufferingRound` | — | — | — | `CompleteSummaryOnShrink` | `CompleteSummaryOnShrink` / `FinishGame` |
| **`RoundSummary`** | — | `BeginBufferingRound` | — | — | — | — | `FinishGame` |
| **`Finished`** | — | — | — | — | — | — | — |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only files in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../.docs/README.md).
