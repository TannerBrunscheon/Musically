# Project Changelog

> **Retention policy:** 7 most recent milestones live in this hot file; older entries roll to [`archive/changelog-history.md`](../archive/changelog-history.md) — see [`RETENTION_RUNBOOK.md`](RETENTION_RUNBOOK.md). Maintained by the Archivist at mission close.

## [2026-12-14] — Production Rollup (`origin/develop` -> `origin/main`)
### Included Issues
- **#22:** Repository Bootstrap, Architecture Docs & Walking Skeleton
- **#23:** Core Solution, DB Schema & PostgreSignalR Backplane
- **#24:** In-Memory Room Engine & String Matcher
- **#25:** Host & Player Web Clients
- **#26:** Pluggable Music Providers (Demo Seeds & Native Spotify Premium)
- **#27:** Load Testing & Crash Recovery Verification
- **#29:** Bootstrap Railway `test` Environment via GitOps
- **#30:** Live Environment Smoke Suite & Test Walkthrough
- **#31:** Automated Compose & Post-Deploy Smoke + README Badges
- **#32:** Browser Audio Unlock & MPEG-1 MP3 Compatibility
- **#33:** 60s Rounds, Start-From-Beginning Playback & Dual Title/Artist Bag Guessing
- **#34:** Automated Demo Game Runner & Realistic Bot Crowd
- **#35:** Paginated Full-Player Lobby & Clean Reveal-Only Play Screen
- **#36:** Game -> Rounds -> Songs Hierarchy & Dual Bottom-Up Chunked Scoreboards
- **#37:** Separate Host Admin Console, Live Moderation & Upcoming Song Queue Editor
- **#38:** Room & Round Options Panel (Host Setup & Live Admin Controls)
- **#39:** Globally Unique Usernames & Music-Themed Random Guest Names
- **#41:** OpenTelemetry Distributed Tracing on Railway (`test`)
- **#70:** Refactor Oversized Files to .NET & Vue Best Practices (Zero Behavior Change)
- **#75:** Event-Sourced Room Timeline, Deterministic Simulation Harness & Game Tape Replay
- **#76:** Microsoft Orleans Virtual Actors (Zero-Lock Room Grains)
- **#83:** Miscellaneous Architecture Deepening (GameHubClient RPCs & RoomLifecycle Split)
- **#85:** Eliminate late-bound summary-timer closures in Host composables
- **#103:** 4-Layer Pure N-Level Kernel (0..3) & Storage/Flow Separation

## [#103] Slice 4 — Strict `0..3` Infrastructure-Purity DAG Guards, Docs Sync & `Musically.LoadTest` Final Gate — 2026-12-14
### Changed
- **Strict Layer `0–3` Infrastructure-Purity Enforcement (`Musically.Tests/Game/EngineArchitectureDagTests.cs`):** Added `EngineTier_DefinesStrictFourLayerHierarchy_0Through3`, expanded `CollectInspectedDependencyTypes` across base types, interfaces, and private fields, and enforced `AssertInfrastructurePurity` so **Layers `0–2`** reference zero `Musically.API.Persistence.*`, `Npgsql.*`, `Orleans.*` runtime types, `Microsoft.AspNetCore.SignalR.*`, `Musically.API.Hubs.*`, `Musically.API.Music.*`, or `Musically.API.Gateways.*`, and **Layer `3` (`Grains/`)** references zero `Musically.API.Persistence.*`, `Npgsql.*`, `Musically.API.Music.*`, or `Musically.API.Gateways.*` implementations (`GrainGatewayPorts` only).
- **Architecture Docs & **ADR 11** Acceptance (`.docs/`, `Musically.Tests/Game/README.md`):** Marked **ADR 11** `Accepted` (`#103`) in `.docs/architecture/architecture-decisions.md`, synchronized `.docs/architecture/engineering-standards.md`, `.docs/architecture/runtime-topology.md`, and `Musically.Tests/Game/README.md` to the `0..3` kernel + reactive projector + `Gateways/` shell.
### Verified
- `dotnet build Musically.sln --no-restore` (`0` warnings/errors), `dotnet test Musically.sln --no-build` InMemory (**`339/339` passed**, including `18/18` in `EngineArchitectureDagTests`), `MUSICALLY_TEST_DB=... dotnet test Musically.sln --no-build` against PostgreSQL 17 + Flyway (**`339/339` passed**), `Musically.Web` (`lint:oxlint` `0` errors across `96` files, `vue-tsc` + `vite build` clean, `vitest` **`13/13` files, `64/64` passed**), and `./scripts/run-loadtest.sh compose standard` (**PASS** — `20` hosts + `1000` players / `1020` concurrent WS, `SubmitGuess:RoundTrip` `4000/4000` Ok `0.00%` err, p50 `1.0 ms`, p95 `1.6 ms`, max `14.7 ms`, `0` payload violations, `4000/4000` Postgres DB parity `score parity = True`, `SIGKILL` crash recovery `1529 ms`).

## [#103] Slice 3 — Pure `L2` Feature Rules, Edge `Gateways/` & `L3` `RoomGrain` Actor Cutover (`0..3`) — 2026-12-14
### Changed
- **`EngineTier` `0..3` & Pure `Layer 2` Feature/Tick Separation (`Musically.API/Game/`):** Compressed `EngineTier` to `0..3` (`Kernel = 0, Shared = 1, Feature = 2, Host = 3`), moved `RoomTickDecisions`, `SummaryTickDecisions`, `RoomTickOutcome`, and `SummaryTickOutcome` into pure `Layer 2` (`Game/Tick/`), moved `StartRoundPreparation` to `Layer 1` (`Game/Shared/`), stripped `Persistence.*` and `Music.*` dependencies out of `Queue/`/`Options/`/`Moderation/`/`Guessing/`/`Recovery/`, and updated `[EngineLayer(...)]` + `[Layer N]` XML docs across `Game/**`.
- **Edge `Gateways/` & `Layer 3` `Grains/` Port Inversion (`Musically.API/Gateways/`, `Game/Grains/`):** Relocated `16` pre-grain I/O coordinators and planners (`RoomLifecycleService`, `RoomMembershipService`, `ConnectionPresenceService`, `GameFlowService`, `RoundQueueService`, `StageDisplayService`, `RoomOptionsService`, `RoomModerationService`, `PlaybackCoordinator`, `GuessEvaluationService`, `RoomRecoveryService`, `RoomReplayService`, `RoomCreationPlanner`, `QueueTrackResolver`, `RoundTrackPreparationGateway`, `RoomGrainStorageGateway`) into outer `Musically.API/Gateways/`, retired `Game/Lifecycle/`, moved `IRoomGrain`, `ActiveRoomRegistry`, `Grain*Contracts`, `InitializeCreatedRoomRequest`, and `OrleansStartupRecoveryTask` into `Game/Grains/` (`Layer 3`), and decoupled grain auto-advance, heartbeats, cold tail reads, and startup crash recovery via `GrainGatewayPorts` so `Layers 0–3` import zero persistence/music assemblies.
- **DI, Tests & Shelf Indexes (`Musically.API/`, `Musically.Tests/`):** Wired new `Layer 3` gateway ports in `GameEngineServiceCollectionExtensions` and `EngineTestHarness`, migrated `EngineArchitectureDagTests` to `0..3` tiers, added `Gateways/README.md` & `Game/Tick/README.md`, and updated `Game/`, `Engine/`, `Shared/`, `Flow/`, `Queue/`, `Guessing/`, and `Grains/` Shelf Indexes.
### Verified
- `dotnet build Musically.sln --no-restore` (`0` warnings/errors), `dotnet test Musically.sln --no-build` InMemory (**`338/338` passed**), `MUSICALLY_TEST_DB=... dotnet test Musically.sln --no-build` against PostgreSQL 17 + Flyway (**`338/338` passed**), and `Musically.Web` (`lint:oxlint` `0` errors across `96` files, `vue-tsc` + `vite build` clean, `vitest` **`13/13` files, `64/64` passed**).

## [#103] Slice 2 — Pure `L0` Kernel & `L1` Shared Room Rules (`Zero SignalR / Hubs / Persistence`) — 2026-12-14
### Changed
- **Pure `Layer 0` Rules, Projections & Contracts (`Game/Rules/`, `Game/State/`, `Game/Engine/`, `Hubs/`):** Extracted `RoomDomainRules` (`Musically.API.Game`) from `GameGroupNames`, relocated `PlayerJoinResult` and `ConnectionRole` into `Game/State/`, moved sorted roster pagination into `RoomStateProjections`, stripped `Hubs` & `Persistence` imports out of `Game/State/`, `Game/Rules/`, `Game/Events/`, `IRoomGrain`, `InitializeCreatedRoomRequest`, and `GameFlowDecisions`, and moved `RoomBroadcaster`, `ConnectionBinding`, and `ConnectionBindingRegistry` to Edge `Musically.API/Hubs/`.
- **Shared `Layer 1` Consolidation (`Musically.API/Game/Shared/`):** Consolidated `HostAuthorization`, `EndRoundTickAction`, `RoundEndTransition` (`TransitionToRoundSummary`), `LifecycleOutcomes` (`LifecycleDecisions` taking `ConnectionRole`), and `RoomCreationRuntimePlanner` (`CreateRuntimeState`) into pure Layer `1` `Musically.API.Game.Shared` (zero SQL stores, Orleans, or SignalR), decoupling `StageDisplayDecisions` and `ModerationDecisions` from transport binding dictionaries and registering `Musically.API.Game.Shared` at Layer `1` in `EngineArchitectureDagTests`.
- **Shelf Indexes:** Added `Game/Shared/README.md` and updated `Game/`, `Engine/`, `Lifecycle/`, `Flow/`, `Rules/`, `State/`, `Hubs/`, and `Persistence/Rooms/` Shelf Indexes.
### Verified
- `dotnet build Musically.sln --no-restore` (`0` warnings/errors), `dotnet test Musically.sln --no-build` InMemory (**`338/338` passed**), `MUSICALLY_TEST_DB=... dotnet test Musically.sln --no-build` against PostgreSQL 17 + Flyway (**`338/338` passed**), and `Musically.Web` (`lint:oxlint` `0` errors across `96` files, `vue-tsc` + `vite build` clean, `vitest` **`13/13` files, `64/64` passed**).

## [#103] Slice 1 — Domain Value Inversion & Reactive `RoomEvent` Relational Projector — 2026-12-14
### Changed
- **Layer `0` Domain Value Inversion (`Musically.API/Game/State/`, `Game/Engine/`):** Relocated 11 domain value records (`SelectedTrack`, `StartedRoundRecord`, `RoomMusicSourceMetadata`, `RoomRoundPlanSpec`, `PlayerScoreSnapshotRecord`, and `Recovered*`) from `Persistence` to `Musically.API.Game` (`[EngineLayer(EngineTier.Kernel)]`), stripped `Persistence` imports from `Game/State/`, `Game/Events/`, and `RoomStateHydration`, moved `IRoomEventSink` to `Game/Engine/`, and introduced `RoomRelationalProjection` captured inside `RoomRuntimeState.RecordAndApplyEvent`.
- **Reactive `RoomEvent` Projector & Legacy Sink Retirement (`Persistence/Projectors/`):** Deleted `RoundPersistenceHostedService`, `RoundSolveEvent`, `ISolveEventSink`, `NoOpSolveEventSink`, and `Musically.API/Game/Hosting/`; relocated `RoomEventPersistenceHostedService` to `Persistence/Projectors/` paired with sequence-ordered `RoomEventRelationalProjector` (`PostgresRoomEventProjectorBackend`, `InMemoryRoomEventProjectorBackend`, and synchronous `InMemoryRoomEventSink` for InMemory DI/test parity); guarded `RoomStateHydration.ApplyMusicSourceIfMissing` against overwriting live room options with lagging DB reads.
- **Read-Only Track Selection & Docs (`IRoundStore`, `GameFlowService`, `Grains/`, `.docs/`):** Added read-only `SelectNextTrackAsync` to `IRoundStore` and removed inline relational writes from `GameFlowService`, `RoomGrainPlaybackHandler`, `RoomGrainEdgeHandler`, and `RoomGrainLifecycleHandler` (retaining `DrainAsync()` on game completion); updated `EngineTestHarness`, `InMemoryStoreBundle`, `PostgresStoreBundle`, `StrictHotPathStoreSet`, `RoundPersistenceHostedServiceTests`, `Persistence/Projectors/README.md`, and architecture docs.
### Verified
- `dotnet build Musically.sln --no-restore` (`0` warnings/errors), `dotnet test Musically.sln --no-build` InMemory (**`338/338` passed**), `MUSICALLY_TEST_DB=... dotnet test Musically.sln --no-build` against PostgreSQL 17 + Flyway (**`338/338` passed**), `Musically.Web` (`lint:oxlint` `0` errors across `96` files, `vue-tsc` + `vite build` clean, `vitest` **`13/13` files, `64/64` passed**), and `./scripts/run-loadtest.sh compose standard` (**PASS** — `20` hosts + `1000` players, `4000/4000` guesses `0.00%` err, p95 `1.6 ms`, `4000/4000` Postgres DB parity `score parity = True`, `SIGKILL` crash recovery `2011 ms`).

## [#76] Slice 5 — Explicit `[EngineLayer]` Prominence, `Hosting/` Layer `0` Sinks & Generalized DAG Rule — 2026-12-14
### Changed
- **Layer `0` `Hosting/` Sink Separation & `Grains/` Relocation (`Musically.API/Game/`):** Relocated `RoomTickDecisions`, `RoomTickOutcome`, `SummaryTickDecisions`, and `SummaryTickOutcome` from `Musically.API.Game.Hosting` into `Musically.API.Game.Grains`, leaving `Musically.API/Game/Hosting/` holding strictly Layer `0` async batched DB sinks (`RoundPersistenceHostedService`, `RoomEventPersistenceHostedService`, `RoundSolveEvent`), and extracted `RoomGrain.SyncTimer` to eliminate timer registration/disposal duplication (`RoomGrain.cs` `497`L).
- **Explicit `[EngineLayer]` & `[Layer N]` Docs (`Musically.API/Game/**`):** Extended `[EngineLayer]` `AttributeUsage` with `AttributeTargets.Enum | AttributeTargets.Delegate` and annotated every non-private-nested type across `State`, `Events`, `Rules`, `Engine`, `Hosting` (Layer `0`), `Lifecycle` (Layer `1`), `Flow` (Layer `2`), Layer `3` feature folders (`Stage`, `Options`, `Moderation`, `Queue`, `Playback`, `Guessing`, `Recovery`, `Replay`), and `Grains` (Layer `4`) with explicit `[EngineLayer(...)]` attributes and `[Layer N]` XML docs.
- **Generalized Uniform DAG Enforcement & Docs (`EngineArchitectureDagTests.cs`, `.docs/`):** Mapped `Musically.API.Game.Hosting` to Layer `0`, enforced `NamespaceLayers` registration and `[EngineLayer]` parity on every compiled `Musically.API.Game*` type, replaced the Layer `3`-only sibling check with the uniform Layers `1–4` downward/intra-namespace rule (`IsAllowedLayerEdge` + `15` `[InlineData]` cases), and updated `engineering-standards.md`, `architecture-decisions.md`, `Game/README.md`, `Hosting/README.md`, `Grains/README.md`, and `Musically.Tests/Game/README.md`.
### Verified
- `dotnet build Musically.sln --no-restore` (`0` warnings/errors), `dotnet test Musically.sln --no-build` InMemory (**`338/338` passed** including `17/17` in `EngineArchitectureDagTests`), `MUSICALLY_TEST_DB=... dotnet test Musically.sln --no-build` against PostgreSQL 17 + Flyway (**`338/338` passed**), and `Musically.Web` (`lint:oxlint` `0` errors across `96` files, `vue-tsc` + `vite build` clean, `vitest` **`13/13` files, `64/64` passed**).

## [#76] Slice 4 — Orleans Boot Recovery, Legacy Lock/Scanner Deletion, Docs & `Musically.LoadTest` — 2026-12-14
### Changed
- **Boot Recovery, Per-Grain Heartbeats & Idle Deactivation (`Program.cs`, `Game/Grains/`, `Persistence/RoomState/`):** Registered `OrleansStartupRecoveryTask` (`IStartupTask`) and `GrainCollectionOptions.CollectionAge = TimeSpan.FromMinutes(2)` in `Program.cs`, added Layer `0` `GameTimeProvider`, `RoomStateHydration`, and `GrainRecoveryAndReplayContracts`, annotated `Recovered*` persistence records with Orleans serializer IDs, wired active `2 s` heartbeat timers (`IGrainTimer`) and finished-room idle deactivation into `RoomGrain` / handlers, and migrated `RoomLifecycleService`, `RoomMembershipService`, `RoomRecoveryService`, `RoomRecoveryHydrationHelper`, and `RoomReplayService` onto `IRoomGrain`.
- **Legacy Mutex & Global Tick Scanner Removal (`Game/`, `Game/State/`, `DependencyInjection/`):** Deleted the legacy in-memory room dictionary, per-room lock handle, global tick scanner, standalone summary auto-advance service, and background tick hosted service; removed the per-room mutual-exclusion lock and `IDisposable` contract from `RoomRuntimeState`; expanded `EngineArchitectureDagTests` to guard against reintroducing per-room locking or deleted legacy types outside Layer `0` batch sinks.
- **Architecture Docs & Test Harness (`Musically.API/`, `Musically.Tests/`, `.docs/`):** Marked **ADR 10** `Accepted`, updated `.docs/architecture/runtime-topology.md`, `engineering-standards.md`, `Musically.API/AGENTS.md`, and Shelf Indexes, and upgraded `EngineTestHarness` + `CharacterizationHubFixture` + grain recovery/replay integration tests.
### Verified
- `dotnet build Musically.sln --no-restore` (`0` warnings/errors), `dotnet test Musically.sln --no-build` InMemory (**`323/323` passed**), `MUSICALLY_TEST_DB=... dotnet test Musically.sln --no-build` against PostgreSQL 17 + Flyway (**`323/323` passed** prior to a 1-line integration-test comment edit verified by InMemory `323/323`), `Musically.Web` (`lint:oxlint` `0` errors across `96` files, `vue-tsc` + `vite build` clean, `vitest` **`13/13` files, `64/64` passed**), and `./scripts/run-loadtest.sh compose standard` (**PASS** — `20` hosts + `1000` players, `SubmitGuess:RoundTrip` `4000/4000` Ok, p50 `1.0 ms`, p95 `1.6 ms`, max `16.5 ms`, `0` payload budget violations, `4000/4000` DB parity, `SIGKILL` crash recovery `1526 ms`).

---

**Archive:** Older entries are in [archive/changelog-history.md](../archive/changelog-history.md). Last archive sweep: session 16.
