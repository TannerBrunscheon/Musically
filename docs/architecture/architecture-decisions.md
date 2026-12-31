# Architectural Decision Records (ADRs)

> Captures hard-to-reverse architectural trade-offs cleanly in one canonical hot file (max `accepted`/`proposed` + last 15 sessions of `superseded`/`deprecated`). Format defined in `.agents/skills/lfe-grill-with-docs/ADR-FORMAT.md`.

## ADR Index

| ID | Date | Title | Status | Location |
| :--- | :--- | :--- | :--- | :--- |
| ADR 1 | 2026-12-01 | Host-Led Audio & In-Memory Hot-Path Isolation | Accepted | hot |
| ADR 2 | 2026-12-01 | Single-Replica v1 & Shared-Channel PostgreSignalR | Accepted | hot |
| ADR 3 | 2026-12-01 | Logto OIDC BFF Cookie Auth & Guest-First Claiming | Accepted | hot |
| ADR 4 | 2026-12-06 | Dual-Target Reveal & Game-Round-Song Hierarchy | Accepted | hot |
| ADR 5 | 2026-12-06 | Library-First Engineering (LFE) & GitHub Issue Board Integration | Accepted | hot |
| ADR 6 | 2026-12-06 | Read-Only Silent Stage Display, Within-Round Queue & Public-ID Moderation | Accepted | hot |
| ADR 7 | 2026-12-07 | Extensible `RoomOptionsDto` Contract & Mutability-Tier Separation | Accepted | hot |
| ADR 8 | 2026-12-08 | Facade-Free Engine Collaborators, Role-Segregated Stores & Decide-Then-Dispatch | Accepted | hot |
| ADR 9 | 2026-12-13 | Event-Sourced Room Timeline with Async Causal Persistence & Relational Projections | Accepted (#75) | hot |

---

## ADR 1: Host-Led Audio & In-Memory Hot-Path Isolation
**Status:** Accepted · **Date:** 2026-12-01
- **Context:** Live 100-player trivia rooms suffer audio drift and DB contention if players stream tracks or hits lock Postgres per tick/guess.
- **Decision:** Play audio solely on the Host client (`IHostAudioPlayer`); run reveal schedules, matching, and scoring 100% in memory (`RoomRuntimeState` + `SemaphoreSlim(1,1)`), persisting solves asynchronously via `Channel<RoundSolveEvent>`.
- **Consequences:** Zero client audio desync and sub-100ms guess latency; requires explicit Host playback unlock and periodic 2s sync heartbeats.

## ADR 2: Single-Replica v1 & Shared-Channel PostgreSignalR
**Status:** Accepted · **Date:** 2026-12-01
- **Context:** `PostgreSignalR` fans out server->client broadcasts across instances, not client->server Hub invocations to owning replicas; `PerTarget` routing churns Postgres `LISTEN`/`UNLISTEN`.
- **Decision:** Pin `ChannelRouting.Shared`, single `NpgsqlDataSource`, and `numReplicas = 1` in v1 with Postgres `rounds`/`owner_instance_id` crash recovery.
- **Consequences:** Clean failover & `< 1 KB` `NOTIFY` compliance; horizontal scaling (`numReplicas > 1`) requires adding an owner-forwarding RPC layer first.

## ADR 3: Logto OIDC BFF Cookie Auth & Guest-First Claiming
**Status:** Accepted · **Date:** 2026-12-01
- **Context:** Party players need zero login friction, while Hosts and returning users need secure auth backed by shared `Identity` Logto SSO.
- **Decision:** Keep `.NET 11` as a server-side OIDC BFF (`HttpOnly` `musically.auth` + Postgres `data_protection_keys`) and track guests via UUIDv4 `playerSessionId` claimable post-game via `/api/profile/claim-guest`.
- **Consequences:** Zero JWTs or auth SDKs in `Musically.Web`; CSWSH Origin + CSRF checks protect `/hubs/*` and `/api/*`.

## ADR 4: Dual-Target Reveal & Game-Round-Song Hierarchy
**Status:** Accepted · **Date:** 2026-12-06
- **Context:** Players want multi-song playlists per round and independent `Title`/`Artist` solving without capping live summary scoreboards.
- **Decision:** Model `Game -> GameRound -> Song` (`V6__rounds_and_songs_hierarchy.sql`), support `Absolute` and `Relative` (1,000 top) scoring, and fetch uncapped leaderboards via direct `GetRoomScoreboards` RPC (`StageSummaryUpdated` carries compact summaries `< 4 KB`).
- **Consequences:** Clean uncapped dual scoreboards without exceeding Postgres `NOTIFY` limits; Host/Player panels decomposed into single-purpose Vue components.

## ADR 5: Library-First Engineering (LFE) & GitHub Issue Board Integration
**Status:** Accepted · **Date:** 2026-12-06
- **Context:** Chat-history decay led to monolithic UI components and fragmented docs; work tracking lives on GitHub's built-in repository Issue Board.
- **Decision:** Adopt LFE (`docs/`, `.agents/plans/`, `.agents/skills/lfe-*`, `.agents/pipeline_status.md`) with atomic `< 6,000` char docs, integrated with GitHub's native `PlanningStatus` (`Todo`, `In progress`, `In review`, `Done`) + `status:*` labels via `.agents/scripts/gh_project.py`.
- **Consequences:** Predictable Architect -> Builder -> Inspector -> Archivist workflow backed by the repo's native Issue Board and Active tab without external Project V2 PATs.

## ADR 6: Read-Only Silent Stage Display, Within-Round Queue & Public-ID Moderation
**Status:** Accepted · **Date:** 2026-12-07
- **Context:** Splitting Host and TV Stage risks double-play, secret leaks, playlist drift, or premature auto-advance.
- **Decision:** Play audio solely on `/host`; keep `/stage` silent (`NotifyStageRevealCompleted` / `CompleteScoreboardReveal`); keep `queued_track_ids` edits within-round; key moderation by public `playerId` + `room_kicked_players`.
- **Consequences:** Zero double-play or secret leakage and frame-aligned Stage reveals without interrupting gameplay.

## ADR 7: Extensible `RoomOptionsDto` Contract & Mutability-Tier Separation
**Status:** Accepted · **Date:** 2026-12-07
- **Context:** Adding room/pacing settings one RPC at a time fragments Hub contracts, scatters toggles across Host views, and obscures which rules lock once Round 1 begins.
- **Decision:** Model settings in an extensible `RoomOptionsDto` (`UpdateRoomOptions` + `RoomOptionsUpdated` delta + `V10` persistence + `RoomSyncSnapshotDto`) backing one modular `HostSettingsPanel.vue` organized into **Live Pacing/Audio** and **Lobby-Locked Game Rules** (`ScoringMode`) with draft-and-save semantics, while per-round queue adjustments stay dedicated in `HostQueueEditorPanel.vue`.
- **Consequences:** Adding future settings (duration, dynamic rounds `#48`, Stage reveal modes `#49`) extends one payload and panel without Hub/UI sprawl or inconsistent post-start mutations.

## ADR 8: Facade-Free Engine Collaborators, Role-Segregated Stores & Decide-Then-Dispatch

**Status:** Accepted (`#70`)
**Date:** 2026-12-08 (Updated 2026-12-13 at Mission close)

`RoomEngineService` (4.3k lines, deleted in Slice 4) is decomposed into DI-registered collaborators over a shared `RoomRegistry` / `AcquireLockAsync` / `RoomBroadcaster` core with **no facade** — `GameHub`, `RoomTickHostedService`, and tests consume collaborators directly. Fat `IRoomStateStore` / `IRoomDirectoryService` are segregated into role interfaces (one owner per operation). Every collaborator follows **decide-then-dispatch**: a pure transition under the per-room lock returns an outcome `union`; broadcasts/persistence run after release in explicit code order. An in-process event bus and an event-sourced round log were rejected: bus subscription order would hide wire-observable broadcast sequencing, and event sourcing requires schema changes and hot-path writes; revisit only for multi-replica owner-forwarding or replay/audit needs. Zero-behavior-change is proven by frozen hub-level characterization tests plus the `Musically.LoadTest` gate.

- **Explicit FSM & Layer `0..4` DAG (Implemented in Slice 5):** `RoomRuntimeState.Status` is `private set`, guarded by `RoomStateMachine.AllowedTransitions` (`7x7`) and atomic transition methods (`RoomStateMachineTests`). Engine types carry explicit `[EngineLayer(...)]` + `[Layer N]` metadata and form a strict uniform Layer `0..4` DAG (`Kernel/State/Events/Rules/Hosting 0 -> Lifecycle 1 -> Flow 2 -> Stage/Options/Moderation/Queue/Playback/Guessing/Recovery/Replay 3 -> Grains 4`) with zero cross-namespace sibling dependencies across Layers `1–4` (`targetLayer < sourceLayer` or same namespace) and zero `IServiceProvider` locators, enforced by `EngineArchitectureDagTests`. Full Mermaid DAG, layer table, and `7x7` FSM transition table live in [`Musically.API/Game/README.md`](../../Musically.API/Game/README.md).
- **Slice 5 Addendum (`RoomRuntimeState` Size Budget):** Moving the 5 co-located types (`RoomRoundConfig`, `RoomRoundPlanState`, `RoomQueuePlanner`, `RoomPlayerState`, `RoundSolveRecord`) out of `RoomRuntimeState.cs` into `Game/State/` leaves ~818 lines because DTO/leaderboard/persistence snapshot builders (`Build*`, `FinalizeRoundScores`, `BuildPlayerScoreSnapshots`, ~332 lines) remain on `RoomRuntimeState`. Slice 5 will both move those types into one-type-per-file `Game/State/` and extract the ~332-line projection/snapshot builders so `RoomRuntimeState.cs` drops to ~485 lines (`<= ~500`).

## ADR 9: Event-Sourced Room Timeline with Async Causal Persistence & Relational Projections

**Status:** Accepted (`#75`) · **Date:** 2026-12-13 (Accepted 2026-12-14 at Mission close)

- **Context:** **ADR 8** deferred an event-sourced round log for v1 to avoid schema changes and hot-path DB writes. Issue `#75` introduces deterministic simulation testing, event-log replay recovery, and post-game Game Tape Replay ahead of `#76` (Orleans `JournaledGrain`), while preserving `< 100 ms` guess latency (`1.0 ms` p95 baseline), `Musically.Tests/Characterization/**`, and relational Profile/LoadTest queries.
- **Decision:** Keep all `RoomRuntimeState` transitions driven by pure `Decide*` -> immutable `RoomEvent` records -> pure left-fold `Apply(state, event)` in memory under the per-room `SemaphoreSlim(1, 1)`. Persist causal domain events (and round-boundary `room_snapshots`) asynchronously via bounded `Channel` batching to `V11` PostgreSQL tables (`room_events`, `room_snapshots`) rather than writing synchronously on the hot path or persisting per-tick `CharRevealed` rows (character reveals are derived deterministically during replay from `RoundStarted` `revealSeed` + clock/pause/drift events). Existing relational tables (`rooms`, `rounds`, `room_players`, `round_results`) remain updated as read projections, while crash recovery replays `snapshot + tail room_events` (falling back to relational recovery only for legacy pre-`V11` rooms).
- **Consequences:** Preserves zero sync DB I/O on `SubmitGuess` and `250 ms` ticks, unlocks `>= 1,000`-seed deterministic simulation testing and post-game `GET /api/rooms/{roomCode}/replay` (public-safe once `Finished`), and prepares a drop-in `Decide`/`Apply` core for `#76` Orleans grains; requires keeping relational projection writes and event-log sequence order aligned until `#76`/`#77`.
- **SchemaVersion & Upcaster Foundation (#123 Slice 1):** `RoomEventEnvelope` and `RoomRuntimeSnapshot` carry `CurrentSchemaVersion = 1`; `RoomEventSerializer.UpgradePayload()` and `RoomSnapshotMapper.UpgradeSnapshotPayload()` dispatch versioned `for`-loop upcaster pipelines with `< 1 || > CurrentSchemaVersion` guards. All `[GenerateSerializer]` contracts use contiguous zero-based `[Id(N)]` ordinals enforced by automated CI reflection tests. Golden v1 JSON replay fixtures validate deterministic snapshot ←→ event round-trip parity.
- **Single Authoritative Hydration — Legacy Relational Recovery Fallback Removed (#123 Slice 2):** The relational recovery fallback for pre-`V11` rooms is deleted (`RoomRecoveryHydrationHelper`, `Game/State/Recovered/*`, `RoomMusicSourceMetadata`, join-time `dbSnapshot`/metadata attachment, heavy solve/round/player joins in `PostgresRecoveryQueryHelpers`). `room_snapshots` + tail `room_events` (restored via `RoomSnapshotMapper.Restore` / `RoomEventStream.Replay`) is now the **sole** live-room hydration path in `RoomGrain` (activation, join hydration, and wake). `IRoomRecoveryStore.ClaimAbandonedActiveRoomsAsync` is a lightweight atomic lease returning claimed `room_code` strings only, and `RoomRecoveryService` wakes each claimed grain via `IRoomGrain.WakeRecoveredRoomAsync()`. Pre-cutover rows are not migrated (clean `SchemaVersion = 1` baseline).
- **Legacy Broadcast, Mask & Hub RPC Cleanup (#123 Slice 3):** Removed `IGameClient.RoundEnded` (and frontend `applyRoundEnded`/listeners), `RoundEndTransition.legacyTop15`, `RoomSyncSnapshotDto.CurrentMask`/`HasSolvedCurrentRound`, `RoomRuntimeState.GetCurrentMask()`, single-target `RevealScheduleBuilder.Build(...)` (dual-target `BuildCombined` only), `GameTapeRoundDto.RoundNumber` fallback, and legacy total-rounds defaults. Renamed `PlayerSummaryDto.LastRoundPoints` → `LastSongPoints` (`[Id(3)]` unchanged) and bumped `RoomRuntimeSnapshot.CurrentSchemaVersion` `1 → 2` with a recursive v1→v2 upcaster (event envelope stays schema 1). Removed Hub methods `CreateRoom`, `SetAutoAdvance`, and `StartNextSong`; standardized on the 7-arg `CreateGameRoom`/`ReplaceAndCreateGameRoom`, `UpdateRoomOptions`, and `StartNextRound` (triple-locked `hubContracts.ts` ↔ `IGameClient.cs` ↔ `WireContractSnapshotTests.cs`).
- **Deferral Sweep — Hydration Residuals, Roster Slimming & Parity (#123 Slice 5):** Slimmed membership join/recover stores to auth-only reads and `PlayerJoinDirectoryResult` (no roster/snapshot builds in relational join paths); removed `CheckDisplayJoinAsync`/`RequiresDbLoad` and relational display-roster adapters (`IRoomRosterReader` now serves host pagination only; Stage display paginates from the hydrated grain); `WakeRecoveredRoomAsync` logs its hydration outcome; Hub `CreateGameRoom`/`ReplaceAndCreateGameRoom` default `totalRounds` to `RoomDomainRules.DefaultTotalRounds = 3` (7-arg wire shape unchanged); the legacy-naming audit remains an on-demand manual check (not CI-wired, Brain decision).

## ADR 10: Single-Threaded Orleans Room Grains (`IRoomGrain`) Over `#75` Event-Log Sink

**Status:** Accepted (`#76`) · **Date:** 2026-12-14

- **Context:** While `#70` / `#83` split the game engine into ADR 8 collaborators and `#75` added an immutable `RoomEvent` stream + Postgres `V11` async batching, concurrency still relies on manual `SemaphoreSlim(1, 1)` locking (`RoomLockHandle`), process-local `RoomRegistry.Rooms`, and global `RoomTickHostedService` `250 ms` / `2 s` scanning loops.
- **Decision:** Model each active trivia room as a single-threaded Microsoft Orleans virtual actor (`RoomGrain : Grain, IRoomGrain` keyed by `roomCode`) running inside an in-process Orleans silo (`UseLocalhostClustering()`, single-replica `numReplicas = 1` until `#77`). `RoomGrain` wraps `RoomRuntimeState` and executes existing pure `Decide*` transitions inside FIFO grain turns with **zero `SemaphoreSlim` locks**, using per-grain `IGrainTimer`s (armed only while `Playing` or `IsSummaryPhase && AutoAdvanceEnabled`), `OnActivateAsync` snapshot+tail hydration, and a one-shot boot recovery task instead of global polling. We explicitly chose plain `Grain` + `#75` bounded `Channel` `IRoomEventSink` persistence over Orleans `JournaledGrain` or `IPersistentState` so `SubmitGuess` avoids blocking Postgres round-trips (`< 1 ms` hot path) and preserves Flyway `V11` `room_events` for Replay & Simulation. SignalR `connectionId -> (roomCode, role, playerSessionId)` bindings stay in an edge `ConnectionBindingRegistry`, and slow external HTTP/DB work (Spotify playlist fetches, creation/join directory queries) runs in thin pre-grain coordinators before entering grain turns.
- **Consequences:** Eliminates manual mutex release ordering bugs and idle tick scanning across the engine, keeps `#75` `GameTapeReplayBuilder` and `Musically.Tests/Simulation/**` untouched, requires Orleans `[GenerateSerializer]` attributes on grain RPC/event contracts, and leaves `UseAdoNetClustering` cross-silo scale-out cleanly decoupled in `#77`.

## ADR 11: 4-Layer Pure N-Level Kernel (`0..3`) & Reactive `RoomEvent` Relational Projector

**Status:** Accepted (`#103`) · **Date:** 2026-12-14

- **Context:** While `#76` eliminated per-room `SemaphoreSlim` mutexes and centralized turn execution inside `RoomGrain`, the 5-layer engine (`0..4`) still mixed `Musically.API.Persistence.*` stores across Layers `0–4`, coupled `Layer 0` (`RoomRuntimeState`, `RoomEvent`, `IRoomGrain`, `Hosting/`) to `Persistence`, `Npgsql`, `Orleans`, and `SignalR`, created a `Coordinator (L3) -> IRoomGrain (L0) -> RoomGrain (L4) -> Rule (L3)` bounce, and isolated `Lifecycle` (`1`) / `Flow` (`2`) as largely empty artificial tiers.
- **Decision:** Reorganize the game engine into a clean **4-Layer Pure N-Level Kernel (`0..3`)** paired with an **Outer Adapter Shell (`Gateways/`, `Hubs/`, & `Persistence/Projectors/`)**:
  - **Layer `0` (`Kernel`):** Pure state, rules (`RoomDomainRules`, `GuessMatcher`, `RevealScheduleBuilder`, `ScoreCalculator`, `TitleSanitizer`), causal event log (`RoomEvent`, `RoomEventReducer`, `GameTapeReplayBuilder`), pure domain value records (`SelectedTrack`, `StartedRoundRecord`, `PlayerJoinResult`, `ConnectionRole`), and pure sink/clock contracts (`IRoomEventSink`, `NoOpRoomEventSink`, `GameTimeProvider`) with **zero** `Persistence.*`, `Npgsql`, `Orleans.*` runtime dependencies, `SignalR`, or `Hubs`.
  - **Layer `1` (`Shared Room Rules`):** Pure `HostAuthorization`, `RoundEndTransition` + `EndRoundTickAction`, `LifecycleDecisions`, `RoomCreationRuntimePlanner`, and `StartRoundPreparation` (`0` I/O / stores / `Orleans.*` / `SignalR`).
  - **Layer `2` (`Isolated Feature & Tick Rules`):** Pure synchronous `Flow`, `Tick` (`RoomTickDecisions`, `SummaryTickDecisions`), `Stage`, `Options`, `Moderation`, `Queue`, `Playback`, `Guessing`, and `Replay` `Decide*`/helper rules — zero cross-feature sibling edges and zero I/O / stores / `Orleans.*` / `SignalR`.
  - **Layer `3` (`Orleans Actor Host`):** `IRoomGrain`, `RoomGrain`, `*Handlers`, `OrleansStartupRecoveryTask`, `ActiveRoomRegistry`, grain contracts, and outbound gateway ports (`GrainGatewayPorts`: `IRoundTrackPreparationGateway`, `IRoomHeartbeatGateway`, `IRoomEventReaderGateway`, `IRoomRecoveryTrigger`) so Layer `3` executes zero direct SQL store writes.
  - **Outer Shell (`Gateways/`, `Hubs/`, & `Persistence/Projectors/`):** Pre-grain coordinators and gateway implementations (`Musically.API/Gateways/`) run synchronous room-code reservation (`RoomLifecycleService.CreateRoomAsync`) and read-only catalog/Spotify queries outside grain turns; `RoomBroadcaster` and `ConnectionBindingRegistry` live at the SignalR Edge (`Musically.API/Hubs/`); `RoomEventPersistenceHostedService` + `RoomEventRelationalProjector` (`Persistence/Projectors/`) maintain relational read tables (`rooms`, `rounds`, `room_players`, `round_results`) asynchronously from emitted `RoomEvent`s (`ISolveEventSink` / `RoundPersistenceHostedService` retired; `FinishGame` calls `DrainAsync()` explicitly).
- **Consequences:** Breaks game flow and rules completely free of inline SQL store calls, eliminates duplicate write logic alongside `#75` `room_events`, collapses artificial `1`/`2` empty tiers into a genuine pure-to-host stack, preserves relational Profile/Replay/LoadTest parity via `DrainAsync()`, and enforces automated purity guards via `EngineArchitectureDagTests` across `Layers 0–3`.

## ADR 12: PostgreSQL-Only Persistence & Cross-Room Relational Projection Boundary

**Status:** Accepted (`#166`) · **Date:** 2026-12-29

- **Context:** After ADR 9 (`#75`), ADR 10 (`#76`), ADR 11 (`#103`), and `#123` Slice 2 (event-sourced `room_snapshots` + tail `room_events` hydration), `Musically.API/Persistence/` carried ~2,960 LOC of duplicate `InMemory*` persistence mirrors plus write-only relational playback projections (`IPlaybackStateStore` updating `paused_at_utc`, `paused_duration_ms`, `drift_adjustment_ms`, `last_known_audio_offset_ms` on `rounds`). Keeping a silent `DBConnectionString == null` fallback also risked booting a misconfigured deployment into ephemeral memory.
- **Decision:**
  - Delete all `InMemory*` persistence implementations from `Musically.API/Persistence/` and fail fast with `InvalidOperationException` inside `AddMusicallyPersistence(...)` when `DBConnectionString` is missing or whitespace.
  - Pure `L0`–`L2` unit tests and `Musically.Tests/Simulation/**` stay zero-DB; `L3`/grain/lifecycle/replay/integration suites run against PostgreSQL via `PostgresStoreBundle` / `PostgresDatabaseFixture`.
  - `RoomEventRelationalProjector` projects strictly state read by cross-room queries (Room Directory, User Profiles, Leagues, Seasons, Match Results). Retire `IPlaybackStateStore` / `PostgresPlaybackStateStore`, drop `PlaybackDriftAdjustedEvent` from the projector, route `PlaybackPausedEvent` / `PlaybackResumedEvent` to `ProjectRoomStatusAsync`, add `ProjectPlaybackStartedAsync` (updating only `rounds.started_at_utc` and `rooms.status`), and drop the four write-only columns from `rounds` via Flyway `V16__drop_rounds_playback_columns.sql`.
- **Consequences:** Eliminates ~2,960 LOC of duplicate store drift and unnecessary intra-round SQL write transactions; prevents silent in-memory startup in misconfigured deployments; requires PostgreSQL (`MUSICALLY_TEST_DB`) to run `L3`/integration suites in `Musically.Tests`.

---

**Archive:** Older entries are in [archive/architecture-decisions-history.md](../archive/architecture-decisions-history.md). Last archive sweep: session 25.
