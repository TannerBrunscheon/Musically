# Shelf Index: `Musically.API/Game`

> Canonical architectural reference for the 4-Layer Pure N-Level Kernel (`0..3`) & Storage/Flow Separation (`ADR 11`), Orleans Room Virtual Actors (`IRoomGrain`), Explicit Layer `0..3` hierarchy (enforced by [`EngineArchitectureDagTests.cs`](../../Musically.Tests/Game/EngineArchitectureDagTests.cs)), and Explicit `7x7` Room Finite State Machine (enforced by [`RoomStateMachine.cs`](./State/RoomStateMachine.cs) & [`RoomStateMachineTests.cs`](../../Musically.Tests/Game/RoomStateMachineTests.cs)). See [`ADR 8`](../../.docs/architecture/architecture-decisions.md#adr-8-facade-free-engine-collaborators-role-segregated-stores--decide-then-dispatch) and [`ADR 10`](../../.docs/architecture/architecture-decisions.md#adr-10-single-threaded-orleans-room-grains-iroomgrain-over-75-event-log-sink).

## Directory Mission
Hosts the 4-layer pure engine kernel (`0..3`) cleanly separated from Edge `Gateways/` and `Persistence/`:
- **Layer `0` (`Kernel`)**: Pure in-memory room state, FSM, causal `RoomEvent` log + reducer/replay, scoring/matching math rules, and `IRoomEventSink`.
- **Layer `1` (`Shared`)**: Pure shared multi-feature room primitives (`HostAuthorization`, `RoundEndTransition`, `LifecycleDecisions`, `RoomCreationRuntimePlanner`, `StartRoundPreparation`).
- **Layer `2` (`Feature`)**: Pure, mutually isolated feature `Decide*` evaluators (`Flow/`, `Tick/`, `Stage/`, `Options/`, `Moderation/`, `Queue/`, `Playback/`, `Guessing/`, `Recovery/`, `Replay/`) with zero SQL/Orleans/SignalR dependencies.
- **Layer `3` (`Host`)**: Microsoft Orleans `RoomGrain` actors, grain contracts (`IRoomGrain`), outbound gateway ports (`GrainGatewayPorts`), and turn handlers (`Grains/`).

## File Registry

| File / Subfolder | Layer | Purpose | Status |
|---|---|---|---|
| [`State/`](State/) | `0` | `RoomStateMachine`, slim zero-lock `RoomRuntimeState`, `RoomRelationalProjection`, domain track/plan/recovery records, and `RoomStateProjections` | Active |
| [`Events/`](Events/) | `0` | Immutable `RoomEvent` log, `RoomEventEnvelope`, `RoomEventReducer` / `Apply`, `RoomEventStream.Replay`, and `GameTapeReplayBuilder` | Active |
| [`Rules/`](Rules/) | `0` | Pure `GuessMatcher`, `RevealScheduleBuilder`, `ScoreCalculator`, `TitleSanitizer`, and `RoomDomainRules` | Active |
| [`Engine/`](Engine/) | `0` | `EngineLayer` (`0..3`), `GameTimeProvider`, `IRoomEventSink`, and `RoomStateHydration` | Active |
| [`Shared/`](Shared/) | `1` | Shared pure room rules (`HostAuthorization`, `RoundEndTransition`, `EndRoundTickAction`, `LifecycleDecisions`, `RoomCreationRuntimePlanner`, `StartRoundPreparation`) | Active |
| [`Flow/`](Flow/), [`Tick/`](Tick/), `Stage/`, `Options/`, `Moderation/`, [`Queue/`](Queue/), `Playback/`, [`Guessing/`](Guessing/), `Recovery/`, `Replay/` | `2` | Pure, mutually isolated feature & tick evaluators and outcomes (zero SQL/SignalR/Orleans) | Active |
| [`Grains/`](Grains/) | `3` | `RoomGrain`, `IRoomGrain`, `ActiveRoomRegistry`, `GrainGatewayPorts`, `OrleansStartupRecoveryTask`, and grain turn handlers | Active |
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
| `Musically.API.Game.{Flow, Tick, Stage, Options, Moderation, Queue, Playback, Guessing, Recovery, Replay}` | `2` | Layers `0–1` + same namespace (zero cross-namespace sibling edges) | `EngineArchitectureDagTests` |
| `Musically.API.Game.Grains` | `3` | Layers `0–2` + same namespace | `EngineArchitectureDagTests` |

### End-to-End Layer Call Walkthroughs

The sequences below illustrate how Edge (`GameHub`), Layer `1–3` stateless coordinators, Layer `0` contracts (`IRoomGrain`), and Layer `4` Orleans grains collaborate without deadlocks or upward dependencies:

1. **Fast Hot Path (`SubmitGuess`):** Direct Edge -> `IRoomGrain` (`Layer 0`) -> `RoomGrain` (`Layer 4`) -> `GuessEvaluationDecisions` (`Layer 3`) -> Layer `0` rules & async `Channel` sinks (`0` sync DB calls).

```mermaid
sequenceDiagram
    participant Hub as "Edge: GameHub.SubmitGuess"
    participant Contract as "[L0] IRoomGrain"
    participant Grain as "[L4] RoomGrain / RoomGrainPlaybackHandler"
    participant GuessL3 as "[L3] GuessEvaluationDecisions"
    participant Kernel as "[L0] RoomRuntimeState / GuessMatcher / RoomEventStream"
    participant Sinks as "[L0] ISolveEventSink & RoomBroadcaster"

    Hub->>Contract: grains.GetGrain(roomCode).SubmitGuessAsync(...)
    Note over Grain: Orleans FIFO single-threaded actor turn begins
    Contract->>Grain: dispatch turn
    Grain->>GuessL3: EvaluateGuess(state, sid, roundId, guessText, nowUtc)
    GuessL3->>Kernel: GuessMatcher / ScoreCalculator / RecordAndApplyEvent(...)
    Kernel-->>GuessL3: GuessDecisionResult
    GuessL3-->>Grain: result
    opt Correct solve
        Grain->>Sinks: solveEventSink.TryEnqueue(result.SolveEvent)
    end
    Grain->>Sinks: targetCaller.GuessAccepted / GuessRejected + Host notify
```

2. **Pre-Grain External I/O (`UpdateRoundPlaylist`):** `RoundQueueService` (`Layer 3`) performs a fast validation turn, exits the grain for external Spotify HTTP & catalog persistence, then commits via `IRoomGrain`.

```mermaid
sequenceDiagram
    participant Hub as "Edge: GameHub.UpdateRoundPlaylist"
    participant QSvc as "[L3] RoundQueueService & QueueTrackResolver"
    participant Contract as "[L0] IRoomGrain"
    participant Grain as "[L4] RoomGrain & RoomGrainEdgeHandler"
    participant QL3 as "[L3] QueuePlanMutationHelper"
    participant Kernel as "[L0] RoomRuntimeState / RoomEventStream / RoomBroadcaster"

    Hub->>QSvc: UpdateRoundPlaylistAsync(...)
    QSvc->>Contract: EnsureHostAndUnstartedRoundAsync(...)
    Contract->>Grain: Validate host & unstarted round (turn exits)
    Note over QSvc: Outside grain turn — safe for external HTTP / SQL
    QSvc->>QSvc: ResolvePlaylistAsync(...)
    QSvc->>Contract: CommitUpdatedRoundPlaylistAsync(CommitUpdatedPlaylistRequest)
    Contract->>Grain: Dispatch to RoomGrainEdgeHandler
    Grain->>QL3: DecideUpdatePlaylist(...)
    QL3->>Kernel: RecordAndApplyEvent(RoundPlaylistUpdatedEvent)
    QL3-->>Grain: QueueMutationDispatch
    Grain->>Kernel: IRoundStore DB write + broadcaster.RoomQueueUpdated(...)
```

3. **Per-Grain `250 ms` Timer & Off-Turn Auto-Advance (`OnGrainTickTimerAsync`):** Pure Layer `4` tick evaluators call down to Layer `2` `GameFlowDecisions` and return `GrainTickStepResult` (`Layer 0`) so heavy round-start DB/music work executes off-turn before re-entering `RoomGrain`.

```mermaid
sequenceDiagram
    participant Grain as "[L4] RoomGrain (250 ms IGrainTimer)"
    participant Handler as "[L4] RoomGrainRoundHandler"
    participant TickL4 as "[L4] RoomTickDecisions / SummaryTickDecisions"
    participant FlowL2 as "[L2] GameFlowDecisions"
    participant Kernel as "[L0] RoomRuntimeState / IRoomGrain / RoomBroadcaster"
    participant OffTurn as "Off-Turn Task.Run (IRoundStore + IMusicProvider)"

    Grain->>Handler: RunTickStepAsync(state, SyncTimers)
    alt Playing
        Handler->>TickL4: EvaluateRoomTick(state, now)
        TickL4->>FlowL2: TransitionToRoundSummary(...)
        FlowL2->>Kernel: RecordAndApplyEvent + EndRoundTickAction
        Handler->>Kernel: BroadcastRevealChunks / CompleteRound + RoundEnded
    else SummaryPhase and AutoAdvanceEnabled
        Handler->>TickL4: EvaluateSummaryTick(state, now)
        TickL4-->>Handler: AdvanceRoundSummaryAction
        Handler->>FlowL2: PrepareStartNextRound(...) -> StartRoundPreparation
        Handler-->>Grain: GrainTickStepResult(RequiresAutoAdvanceStart: true)
        Note over Grain: Actor turn yields before DB / Spotify resolution
        Grain->>Handler: QueueExternalAutoAdvance(...)
        Handler->>OffTurn: StartRoundForAutoAdvanceAsync + ResolvePlaybackAsync
        OffTurn->>Kernel: grain.CommitStartedRoundAsync(...)
    end
```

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

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only files in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../.docs/README.md).
