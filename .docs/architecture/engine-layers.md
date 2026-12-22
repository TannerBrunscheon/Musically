# Engine Layers Architecture (`0..3` Kernel + Outer Edge Shell)

> **Canonical Reference:** Backed by [`ADR 11`](architecture-decisions.md#adr-11-4-layer-pure-n-level-kernel-03--reactive-roomevent-relational-projector), [`ADR 10`](architecture-decisions.md#adr-10-single-threaded-orleans-room-grains-iroomgrain-over-75-event-log-sink), and [`engineering-standards.md`](engineering-standards.md#decide-then-dispatch-standard), and enforced on every build by [`EngineArchitectureDagTests.cs`](../../Musically.Tests/Game/EngineArchitectureDagTests.cs).

## Index
- 1. The 4+1 Stack (`L0`–`L3` + Outer Edge Shell) — diagram and tier table
- 2. Dependency & Purity Rules (Enforced by `EngineArchitectureDagTests`) — rules 1–9
- 3. End-to-End Call Walkthroughs — `SubmitGuess`, `UpdateRoundPlaylist`, `250 ms` tick, persistence & recovery
- 4. Contributor Cheat Sheet: Where Does New Code Go?

---

## 1. The 4+1 Stack (`L0`–`L3` + Outer Edge Shell)

Musically separates **pure deterministic game logic**, **single-threaded Orleans actor hosting**, and **external I/O (HTTP, SQL, SignalR, Spotify)** into four strict inner engine tiers (`0..3`) surrounded by an outer adapter shell (`Gateways/`, `Hubs/`, `Controllers/`, `Persistence/Projectors/`):

```mermaid
flowchart TD
    Edge["Outer Shell: Controllers / GameHub / Gateways/ / Persistence/Projectors/"]
    Ports["L3 Outbound Ports: GrainGatewayPorts & L0 IRoomEventSink"]

    subgraph L3["Layer 3 — Host (Musically.API.Game.Grains)"]
        Grains["RoomGrain, *Handlers, IRoomGrain, ActiveRoomRegistry, OrleansStartupRecoveryTask"]
    end

    subgraph L2["Layer 2 — Feature (Mutually Isolated Pure Evaluators)"]
        Features["Flow/ · Tick/ · Stage/ · Options/ · Moderation/ · Queue/ · Playback/ · Guessing/ · Replay/"]
    end

    subgraph L1["Layer 1 — Shared (Musically.API.Game.Shared)"]
        Shared["HostAuthorization · RoundEndTransition · LifecycleDecisions · RoomCreationRuntimePlanner · StartRoundPreparation"]
    end

    subgraph L0["Layer 0 — Kernel (State, Events, Rules, Engine)"]
        Kernel["RoomRuntimeState · RoomStateMachine · RoomEventStream · GameTapeReplayBuilder · GuessMatcher · ScoreCalculator · IRoomEventSink"]
    end

    Edge -->|calls IRoomGrain RPCs| Grains
    Edge -. implements .-> Ports
    Grains -. invokes outbound I/O .-> Ports
    Grains --> Features
    Grains --> Shared
    Grains --> Kernel
    Features --> Shared
    Features --> Kernel
    Shared --> Kernel
```

| Tier | Enum (`EngineTier`) | Namespaces | Responsibility | Allowed `Game.*` Dependencies |
|---|---|---|---|---|
| **`0`** | `Kernel` | `Musically.API.Game`, `Game.Engine`, `Game.Events`, `Game.Rules` | Authoritative in-memory state (`RoomRuntimeState`) and split state projections (`RoomLeaderboardProjections` for leaderboard/scoreboard families, `RoomSyncProjections` for sync DTOs, persistence snapshots, queue, and host-active-song), explicit `7x7` `RoomStateMachine`, causal `RoomEvent` log & replay (`RoomEventStream`, `GameTapeReplayBuilder`), domain rules (`GuessMatcher`, `ScoreCalculator`, dual-target `RevealScheduleBuilder` with `BuildCombined` only, `RoomDomainRules` as sole owner of room identity/group naming `RoomGroupPrefix`/`HostGroup`/`DisplayGroup`/`PlayersGroup`/`NormalizeRoomCode`, constants, and clamping), `IRoomEventSink`, `[EngineLayer]`, `GameTimeProvider` | Layer `0` only |
| **`1`** | `Shared` | `Musically.API.Game.Shared` | Cross-feature pure helpers shared by multiple Layer `2` evaluators or Layer `3` handlers (`HostAuthorization`, `RoundEndTransition`, `EndRoundTickAction`, `LifecycleDecisions`, `RoomCreationRuntimePlanner`, `StartRoundPreparation`) | Layers `0` + same namespace |
| **`2`** | `Feature` | `Game.{Flow, Tick, Stage, Options, Moderation, Queue, Playback, Guessing, Replay}` | Single-capability pure `Decide*` / `Evaluate*` logic & discriminated `union` outcomes; **zero cross-feature sibling imports** | Layers `0–1` + same namespace |
| **`3`** | `Host` | `Musically.API.Game.Grains` | Single-threaded Orleans actor entrypoint (`RoomGrain`), grain turn handlers (`RoomGrain*Handler`), `IRoomGrain` RPC contract, `ActiveRoomRegistry`, `OrleansStartupRecoveryTask`, and outbound I/O ports (`GrainGatewayPorts`) | Layers `0–2` + same namespace |
| **Edge** | *(Outer Shell)* | `Gateways/`, `Hubs/`, `Controllers/`, `Persistence/`, `Music/` | Pre-grain I/O coordinators, SignalR transport broadcasting (`RoomBroadcaster`, `ConnectionBindingRegistry`), PostgreSQL/InMemory role stores, Spotify/local providers, and `RoomEventPersistenceHostedService` + `RoomEventRelationalProjector` | Layers `0–3` & infrastructure |

---

## 2. Dependency & Purity Rules (Enforced by `EngineArchitectureDagTests`)

[`EngineArchitectureDagTests.cs`](../../Musically.Tests/Game/EngineArchitectureDagTests.cs) uses reflection across `Musically.API.Game*` on every `dotnet test` run to fail fast on any architectural drift:

1. **Exact `EngineTier` `0..3` & Metadata Parity:** Every non-compiler-generated, non-private-nested type under `Musically.API.Game*` must belong to a registered namespace and carry `[EngineLayer(EngineTier.<Tier>)]` + matching `[Layer N]` XML docs matching that namespace's layer (`EngineTier_DefinesStrictFourLayerHierarchy_0Through3`).
2. **Uniform Downward / Same-Namespace Rule (`Layers 1–3`):** A type may depend **only** downward (`targetLayer < sourceLayer`) or on another type in its **exact own namespace** (`targetNamespace == sourceNamespace`). Layer `2` feature namespaces cannot import each other (`Queue` never calls `Playback` directly; shared logic goes in Layer `1` `Game.Shared`).
3. **Zero Cycles & Zero Service Locators / Mutexes:** Full DFS cycle detection across structural (base type, interfaces, constructors, fields, properties) and method-signature dependencies, plus assertions forbidding `IServiceProvider` and `SemaphoreSlim` inside `Musically.API.Game*`.
4. **Strict Infrastructure Purity (`Layers 0–2`):** Pure engine types (`Kernel`, `Shared`, `Feature`) cannot reference `Musically.API.Persistence.*`, `Npgsql.*`, `Orleans.*` runtime types, `Microsoft.AspNetCore.SignalR.*`, `Musically.API.Hubs.*`, `Musically.API.Music.*`, or `Musically.API.Gateways.*`. *(Inert `[GenerateSerializer]` / `[Id(n)]` metadata attributes remain permitted on Orleans RPC value records.)*
5. **Host-Layer Port Boundary (`Layer 3` `Grains/`):** Layer `3` grains and handlers cannot directly depend on `Musically.API.Persistence.*`, `Npgsql.*`, `Musically.API.Music.*`, or concrete `Musically.API.Gateways.*` classes. Instead, they call Layer `3` outbound ports in [`GrainGatewayPorts.cs`](../../Musically.API/Game/Grains/GrainGatewayPorts.cs) (`IRoundTrackPreparationGateway`, `IRoomHeartbeatGateway`, `IRoomEventReaderGateway`, `IRoomRecoveryTrigger`) implemented in `Gateways/`.
6. **Layer 3 → Layer 1/2 Mutation Boundary (`EngineArchitectureDagTests`):** Layer `3` (`Musically.API.Game.Grains`) must never call `RoomRuntimeState.RecordAndApplyEvent` / `RecordAndApplyEvents` directly (enforced via IL inspection in [`EngineArchitectureDagTests.cs`](../../Musically.Tests/Game/EngineArchitectureDagTests.cs)). Direct `L3 -> L0` reads stay friction-free while state mutations route through pure Layer `1`/`2` decisions.
7. **Single Dual-Target Surface:** `RevealScheduleBuilder` exposes only the dual-target `BuildCombined` path (consumed as `CurrentTitleMask` / `CurrentArtistMask`); no single-target reveal builder, legacy mask accessor, or legacy round-end callback exists on `IGameClient` (round end flows via `StageSummaryUpdated` / `StandingsUpdated` / `GameEnded`).
8. **Room Group-Naming Ownership (`RoomDomainRules`):** `Musically.API/Hubs/GameGroupNames.cs` is deleted; Layer `0` `RoomDomainRules` is the sole owner of `RoomGroupPrefix` (`room:`), `HostGroup`, `DisplayGroup`, `PlayersGroup`, and `NormalizeRoomCode`, as well as domain constants, room-code validation/generation, round/song clamping, and roster capping. Hubs, Grains (`RoomGrainEdgeHandler`), Edge services, Auth, Persistence, Simulation, and tests call `RoomDomainRules` directly.
9. **Layer-0 Projection Split:** State projection helpers are split by capability in `Musically.API/Game/State/` — `RoomLeaderboardProjections` (leaderboard/scoreboard) and `RoomSyncProjections` (sync DTO/persistence snapshot/queue/host-active-song) — rather than one monolithic projections file, keeping the `500`-line engine ceiling with unchanged extension-method call sites.

---

## 3. End-to-End Call Walkthroughs

### 3.1 Zero-DB Hot Path (`SubmitGuess`)

Guesses validate framing at the edge, serialize inside `RoomGrain` FIFO turns, run pure Layer `2` matching and Layer `0` event recording, and flush asynchronously:

```mermaid
sequenceDiagram
    participant Hub as "Edge: GameHub.SubmitGuess"
    participant GW as "Edge: Gateways/GuessEvaluationService"
    participant Grain as "[L3] IRoomGrain / RoomGrainPlaybackHandler"
    participant Dec as "[L2] GuessEvaluationDecisions"
    participant Kernel as "[L0] GuessMatcher / ScoreCalculator / RoomEventStream"
    participant Out as "Edge: RoomBroadcaster & IRoomEventSink"

    Hub->>GW: SubmitGuessAsync(roomCode, sid, roundId, guessText, connectionId)
    GW->>Grain: grains.GetGrain(roomCode).SubmitGuessAsync(...)
    Note over Grain: Orleans FIFO single-threaded actor turn
    Grain->>Dec: EvaluateGuess(state, normalizedSid, roundId, guessText, nowUtc)
    Dec->>Kernel: GuessMatcher.IsMatch + ScoreCalculator + RecordAndApplyEvent(PartSolvedEvent)
    Kernel-->>Dec: GuessDecisionResult(GuessOutcome)
    Dec-->>Grain: result
    Note over Kernel,Out: RoomRuntimeState forwards PartSolvedEvent asynchronously to IRoomEventSink
    Grain->>Out: broadcaster.Client(connectionId).GuessAccepted / GuessRejected + Host notify
```

### 3.2 Pre-Grain External I/O (`UpdateRoundPlaylist`)

Slow Spotify API calls and database catalog reads happen in `Gateways/RoundQueueService` **outside** grain turns so gameplay and `250 ms` ticks never block:

```mermaid
sequenceDiagram
    participant Hub as "Edge: GameHub.UpdateRoundPlaylist"
    participant GW as "Edge: Gateways/RoundQueueService & QueueTrackResolver"
    participant Grain as "[L3] RoomGrain & RoomGrainEdgeHandler"
    participant Dec as "[L2] QueuePlanMutationHelper"
    participant Shared as "[L1] HostAuthorization"
    participant Kernel as "[L0] RoomRuntimeState / RoomEventStream"

    Hub->>GW: UpdateRoundPlaylistAsync(...)
    GW->>Grain: EnsureHostAndUnstartedRoundAsync(hostUserId, hostToken, gameRoundNumber)
    Grain->>Shared: VerifyHostCredentials(...)
    Grain-->>GW: Turn exits before external I/O
    Note over GW: Outside grain turn — safe for Spotify HTTP & SQL catalog reads
    GW->>GW: ResolvePlaylistAsync(...) -> SelectedTrack[]
    GW->>Grain: CommitUpdatedRoundPlaylistAsync(CommitUpdatedPlaylistRequest)
    Grain->>Dec: DecideUpdatePlaylist(state, request, nowUtc)
    Dec->>Kernel: RecordAndApplyEvent(RoundPlaylistUpdatedEvent)
    Dec-->>Grain: QueueMutationDispatch
    Grain-->>Hub: broadcaster.Host(...).RoomQueueUpdated(dispatch.UpdatedQueue)
```

### 3.3 Per-Grain `250 ms` Tick & Off-Turn Auto-Advance (`RunTickStepAsync`)

[`RoomGrain`](../../Musically.API/Game/Grains/RoomGrain.cs) arms its `250 ms` `IGrainTimer` only while `Playing` or `IsSummaryPhase && AutoAdvanceEnabled`, evaluating pure Layer `2` rules (`Game.Tick/`) and yielding off-turn before calling [`IRoundTrackPreparationGateway`](../../Musically.API/Game/Grains/GrainGatewayPorts.cs):

```mermaid
sequenceDiagram
    participant Grain as "[L3] RoomGrain (250 ms IGrainTimer)"
    participant Handler as "[L3] RoomGrainRoundHandler"
    participant Tick as "[L2] RoomTickDecisions / SummaryTickDecisions"
    participant Flow as "[L2] GameFlowDecisions"
    participant L1 as "[L1] RoundEndTransition & StartRoundPreparation"
    participant OffTurn as "Off-Turn Task.Run -> IRoundTrackPreparationGateway"

    Grain->>Handler: RunTickStepAsync(state, SyncTickTimer)
    alt Playing
        Handler->>Tick: EvaluateRoomTick(state, now)
        Tick->>L1: EndRoundTickAction (when expired or early-end)
        Handler->>Handler: BroadcastRevealChunks / DispatchEndRoundAsync
    else SummaryPhase and AutoAdvanceEnabled
        Handler->>Tick: EvaluateSummaryTick(state, now)
        Tick-->>Handler: AdvanceRoundSummaryAction
        Handler->>Flow: PrepareStartNextRound(...) -> StartRoundPreparation
        Handler-->>Grain: GrainTickStepResult(RequiresAutoAdvanceStart: true)
        Note over Grain: Grain turn exits before DB / Spotify resolution
        Grain->>Handler: QueueExternalAutoAdvance(...)
        Handler->>OffTurn: trackPrepGateway.PrepareNextTrackAsync(roomCode, prep)
        OffTurn->>Grain: grain.CommitStartedRoundAsync(started, resolvedTrack, prep)
    end
```

### 3.4 Reactive Persistence, `DrainAsync()`, & Crash Recovery

[`RoomEventPersistenceHostedService`](../../Musically.API/Persistence/Projectors/RoomEventPersistenceHostedService.cs) consumes causal events from Layer `0` `IRoomEventSink` via a bounded `Channel`, batch-writes `V11` `room_events` / `room_snapshots`, and projects relational SQL tables in sequence via [`RoomEventRelationalProjector`](../../Musically.API/Persistence/Projectors/RoomEventRelationalProjector.cs):

- **Finish Consistency:** Game completion (`RoomLifecycleService.FinishGameAsync` and grain final-song completion) explicitly calls `IRoomEventSink.DrainAsync()` so `rounds`, `round_results`, `room_players`, and `rooms` are consistent before Profile / Replay queries run.
- **Startup Recovery:** [`OrleansStartupRecoveryTask`](../../Musically.API/Game/Grains/OrleansStartupRecoveryTask.cs) (`L3`) invokes [`IRoomRecoveryTrigger`](../../Musically.API/Game/Grains/GrainGatewayPorts.cs), implemented by `Gateways/RoomRecoveryService`, which claims abandoned rooms via the lightweight `IRoomRecoveryStore` atomic lease (expiry + `room_code`-only claims) and wakes each claimed grain via `IRoomGrain.WakeRecoveredRoomAsync()`. `RoomGrain.OnActivateAsync` / `WakeRecoveredRoomAsync` read `room_snapshots` + tail `room_events` through [`IRoomEventReaderGateway`](../../Musically.API/Game/Grains/GrainGatewayPorts.cs) and replay them purely via Layer `0` `RoomSnapshotMapper` / `RoomEventStream` — the sole hydration path (no relational fallback or legacy recovered-record types).

---

## 4. Contributor Cheat Sheet: Where Does New Code Go?

| If you are adding... | Put it in... | Layer | Why |
|---|---|---|---|
| New domain state fields, FSM transition, `RoomEvent` variant, or scoring/matching formula | `Musically.API/Game/{State,Events,Rules}/` | **`L0` Kernel** | Pure, deterministic, replay-compatible via `RoomEventReducer` & `GameTapeReplayBuilder` |
| Shared auth guard, summary-end helper, or DTO shared across 2+ Layer `2` features | `Musically.API/Game/Shared/` | **`L1` Shared** | Preserves zero cross-feature coupling at Layer `2` |
| Pure gameplay/queue/moderation/options/`#48`/`#55`/`#56` state transition (`Decide*`, outcome `union`) | `Musically.API/Game/<Feature>/` | **`L2` Feature** | Unit-testable without Orleans, SignalR, or Postgres |
| New Orleans grain RPC, grain turn orchestration, timer rule, or outbound `L3` I/O port | `Musically.API/Game/Grains/` | **`L3` Host** | Keeps actor serialization FIFO and I/O decoupled via `GrainGatewayPorts` |
| Hub endpoint, HTTP controller, pre-grain DB/Spotify orchestration, or `GrainGatewayPorts` adapter | `Musically.API/{Hubs,Controllers,Gateways}/` | **Edge** | Runs external HTTP and SQL safely outside grain turns |
| Relational SQL read projection for a new `RoomEvent` | `Musically.API/Persistence/Projectors/{,Postgres,InMemory}/` | **Edge** | Keeps hot paths free of inline SQL writes while maintaining Postgres/InMemory parity |
