# Project Changelog

> **Retention policy:** 7 most recent milestones live in this hot file; older entries roll to [`archive/changelog-history.md`](../archive/changelog-history.md) — see [`RETENTION_RUNBOOK.md`](RETENTION_RUNBOOK.md). Maintained by the Archivist at mission close.

## [#75] Slice 3 — `V11` `room_events` & `room_snapshots`, Async Batch Persistence & Recovery — 2026-12-13
### Changed
- **Flyway `V11` & Stores (`Musically.Database/`, `Persistence/RoomState/`):** Added `V11__room_events_and_snapshots.sql` (`room_events`, `room_snapshots`), updated all 5 Postgres test fixtures + `Musically.Database/README.md`, and implemented `IRoomEventStore` (`PostgresRoomEventStore` with batch `UNNEST` idempotent inserts & monotonic snapshot upserts; `InMemoryRoomEventStore`).
- **Codec, Snapshots & Bounded Channel Writer (`Game/Events/`, `Game/Hosting/`):** Added `RoomEventSerializer` (redacting plaintext `DisplayToken` from persisted DB JSONB), `RoomSnapshotMapper` (`RoomRuntimeSnapshot` capture/restore), `RoomEventStream.RestoreSnapshotCursor`, and Layer `0` `IRoomEventSink` / `RoomEventPersistenceHostedService` (`25 ms` / `200` batching, excluding `CharRevealedEvent` ticks, capturing round-boundary snapshots).
- **Crash Recovery & Hot-Path Proof (`Game/Recovery/`, `Musically.Tests/`):** Upgraded `RoomRecoveryService` + extracted `RoomRecoveryHydrationHelper` for concurrent `snapshot + tail` recovery with relational solve/player reconciliation and pre-`V11` fallback; added `PostgresRoomEventAndRecoveryTests` (`StrictHotPathStoreSet` zero sync DB proof & Postgres 17 `V11` tests).
### Verified
- `dotnet build Musically.sln --no-restore` (`0` warnings/errors), `MUSICALLY_TEST_DB=... dotnet test Musically.sln --no-build` (**`303/303` passed against Postgres 17 + Flyway `V11`**), `./scripts/run-loadtest.sh compose standard` (**PASS** — `20x50`, `4000/4000` parity, `0.9 ms` p95 Guess, `882 ms` SIGKILL crash recovery), `oxlint`/`build` clean, `60/60` Vitest.

## [#75] Slice 2 — Deterministic Simulation Harness (`>= 1,000` Seeded Runs) & `#55`/`#56` Docs — 2026-12-13
### Changed
- **Deterministic Simulation Harness (`Musically.Tests/Simulation/`):** Added `SimulationClock`, `SimulationActionExecutor` (`478`L), `SimulationControlActions` (`194`L), `RoomInvariantChecker` (`239`L), `RoomSimulationRunner` (`49`L), and `RoomDeterministicSimulationTests` (`90`L) plus Shelf Index `README.md`, exercising guesses/cooldowns, `250 ms` ticks, backward/forward drift spikes (`> 400 ms`), host disconnects (`> 3 s`), heartbeat timeouts (`> 6 s`), moderation, mid-game queue edits/shrinks, options, and mid-game `RoomEventStream.Replay` restarts with zero production changes to `Musically.API`.
- **Extension Hooks Docs (`.docs/architecture/simulation-harness.md`):** Documented the simulation loop alongside concrete causal `RoomEvent` & invariant integration hooks for `#55` (Drink Raffles) and `#56` (Teams Mode), indexed in `.docs/architecture/README.md` and `.docs/README.md`.
### Verified
- `dotnet build Musically.sln --no-restore` (`0` warnings/errors), `dotnet test Musically.sln --no-build --filter "FullyQualifiedName~Simulation"` (`3/3` passed in `863 ms` — `1,000` seeded scenarios + `250` drift/disconnect storms + `20` same-seed double-runs), `dotnet test Musically.sln --no-build` (`299/299` passed without `MUSICALLY_TEST_DB`), `oxlint` (`0` issues), `npm --prefix Musically.Web run build` (clean), and `60/60` Vitest.

## [#75] Slice 1 — Immutable `RoomEvent` Log & Pure `Apply` Left-Fold Engine — 2026-12-13
### Changed
- **Layer `0` Event Log & Pure Reducer (`Musically.API/Game/Events/`):** Added 28 immutable `RoomEvent` records across `RoomLifecycleEvents`, `RoomGameplayEvents`, and `RoomControlEvents`, C# 15 `RoomEvent` union, `RoomEventEnvelope` (`Seq`, `OccurredAtUtc`, `SchemaVersion = 1`), pure static `RoomEventReducer.Apply` + split domain appliers (`0` DB/I/O, `0` `DateTimeOffset.UtcNow`), and `RoomEventStream` (`AppendAndApply`, `Replay` via `events.Aggregate`).
- **`RoomRuntimeState` & Collaborator Migration (`Musically.API/Game/`):** Added `EventStream`, `RecordAndApplyEvent`, and deterministic `createdAtUtc` to `RoomRuntimeState`, locked event-owned setters to `internal set`, extracted `BuildHostActiveSong` / `BuildRoomQueue` into `RoomStateProjections` (`461`L) and `RecomputeAllGameScores` into `RoomScoringExtensions`, slimmed `RoomRuntimeState.cs` (`495` -> `437`L), and migrated Layers `1–3` (`Engine`, `Lifecycle`, `Flow`, `Stage`, `Options`, `Moderation`, `Queue`, `Playback`, `Guessing`, `Hosting`) to emit events via `RecordAndApplyEvent`.
- **DAG Cleanup & Documentation:** Removed `Flow -> Queue` (`BuildRoomQueueUnderLock` moved to Layer `0`), moved `RoomTickHostedService` into `namespace Musically.API.Game.Hosting;` (removing its override in `EngineArchitectureDagTests`), updated `CONTEXT.md`, `.docs/domain/{glossary,http-endpoints}.md`, `ADR 9` (`.docs/architecture/architecture-decisions.md`), `Musically.API/Game/README.md`, `State/README.md`, and `Events/README.md`.
### Verified
- `dotnet build Musically.sln --no-restore` (`0` warnings/errors), `dotnet test Musically.sln --no-build` (`296/296` passed without `MUSICALLY_TEST_DB`, including `4/4` new `RoomEventReplayTests` covering all 28 event types, `1..N` prefix replay, `Relative` & `Absolute` scoring, and `EngineArchitectureDagTests`), `npm --prefix Musically.Web run lint:oxlint` (`0` issues), `npm --prefix Musically.Web run build` (clean), and `npm --prefix Musically.Web test -- --run` (`60/60` passed).

## [#85] Reactive Host Summary Countdown & Closure Removal — 2026-12-13
### Changed
- **Reactive Timer Ownership (`Musically.Web/src/composables/`):** Removed `isSummaryStage`, `scoreboardRevealed`, `startSummaryCountdown`, and `stopSummaryTimer` callbacks from `UseHostRoomOptionsParams` (`useHostRoomOptions.ts`), moved summary countdown start/stop reactions into `useHostSummary.ts` via `watch([autoAdvanceEnabled, summaryDurationMs], ..., { flush: 'sync' })`, and eliminated late-bound placeholder closures (`startSummaryCountdownFn`, `stopSummaryTimerFn`) from `useHostGame.ts`.
### Verified
- `npm --prefix Musically.Web run lint:oxlint` (`0` warnings/errors across `89` files), `npm --prefix Musically.Web run build` (`vue-tsc --build` + `vite build` clean), `npm --prefix Musically.Web test -- --run` (`12` files, `60/60` passed including new `useHostSummary` reactivity & non-interference tests), `dotnet test Musically.sln --no-restore` (`292/292` passed).

## [Scout] GitHub Issue Board Normalization — 2026-12-13
### Changed
- **GitHub Issues (`33` open issues):** Stripped legacy `[Card XXX]` / `(Milestone N)` prefixes from every title, created and applied primary type labels (`feature`, `refactor`, `core`, `chore`) alongside preserved `status:*` and complete `area:*` labels per `LLM_AGENT_GUIDE.md` §10, and standardized all descriptions to `## Goal` + `- **Depends On:**` + `## Scope` + `## Acceptance Criteria` with `#<issue>` cross-references (removing redundant in-body status/kanban migration footers).
- **Roadmap (`.docs/strategy/roadmap.md`):** Removed the remaining legacy Card identifier from the `#70` milestone entry.
### Verified
- `python3 .agents/scripts/gh_project.py board` (`14` Todo, `19` In review; zero legacy Card numbers remaining), `python3 -m py_compile .agents/scripts/gh_project.py`.

## [#70] Slice 7 — Integration Test Split, Engineering Standards & LoadTest Gate — 2026-12-13
### Changed
- **Integration Test Split (`Musically.Tests/Integration/`):** Unfroze and split `Musically.Tests/ApiIntegrationTests.cs` (`792` lines, deleted) into `ApiIntegrationTestBase.cs` (`129`L), `AuthIntegrationTests.cs` (`188`L, 5 `[Fact]`s), `GameHubAndWebSocketIntegrationTests.cs` (`117`L, 2 `[Fact]`s), and `ProfileAndTelemetryIntegrationTests.cs` (`342`L, 3 `[Fact]`s) plus Shelf Index `README.md`, preserving all 10 integration tests verbatim.
- **Engineering Standards & ADR 8 Closeout (`.docs/architecture/`):** Documented File, Class & Method Size Budgets, Folder & Namespace Conventions (including C# 15 union-file and `partial` restrictions), Decide-Then-Dispatch Standard, and Vue Component/Composable Boundary Rules in `engineering-standards.md`, marked ADR 8 `Accepted` in `architecture-decisions.md`, and updated `architecture/README.md`.
- **Whole-Repo Size Audit:** Confirmed zero files exceed `500` lines across `Musically.API`, `Musically.Tests`, and `Musically.Web/src` (max: `RoomRuntimeState.cs` `495`L, `HostAdminMonitorPanel.vue` `477`L, `RoundQueueServiceTests.cs` `420`L).
### Verified
- `dotnet build Musically.sln --no-restore` (`0` warnings/errors), `292/292` xUnit (`0` failed/skipped, both without DB and with Postgres 17; `12/12` Characterization, `10/10` Integration), `oxlint` (`0` warnings/errors across `89` files), `vue-tsc --build` + `vite build`, `59/59` Vitest (`12` test files), `npm run typecheck`, and `./scripts/run-loadtest.sh compose standard` (`20x50` = `1,020` WS, 2 rounds, API SIGKILL crash recovery -> **PASS**, `0.00%` error rate, `SubmitGuess:RoundTrip` `1.0 ms` p95, `RevealCharacters` `166 B` max, `RoundEnded/Roster` `2,254 B` max, DB parity `4000/4000`, crash recovery `985 ms`, recorded in `.docs/quality/validation-baselines.md`).

## [#70] Slice 6 — Frontend Decomposition & Spec Split — 2026-12-13
### Changed
- **Audio Driver Split (`Musically.Web/src/audio/`):** Decomposed `HostAudioPlayer.ts` (`967` -> `25`-line barrel) into provider-agnostic root files (`types.ts` with shared `AudioFadeController`, `audioDevices.ts`, `createHostAudioPlayer.ts`) plus isolated provider subfolders `local/` (`Html5AudioPlayer.ts`) and `spotify/` (`SpotifyWebPlaybackPlayer.ts`, `spotifyApi.ts`, `spotifyTypes.ts`) per `.docs/architecture/engineering-standards.md`, preserving public imports.
- **SignalR Hub Client Split (`Musically.Web/src/services/`):** Decomposed `gameHubClient.ts` (`759` -> `316`-line `GameHubClient` transport facade) delegating to `services/hub/{hubContracts.ts, hostHubRpc.ts, queueHubRpc.ts, moderationHubRpc.ts, optionsHubRpc.ts, playerAndStageHubRpc.ts}`.
- **Shared Live State, Scoped Host Context & Capability Composables (`Musically.Web/src/composables/`):** Extracted `useRoomLiveState.ts` (`shallowRef` + `computed` + snapshot/delta folding) shared by `useHostGame.ts` (`1,044` -> `382`L), `usePlayerGame.ts` (`508` -> `409`L), and `useStageDisplay.ts` (`474` -> `375`L); introduced typed `provideHostSession()` / `useHostSession()` in `composables/host/hostSessionContext.ts` with panel-owned composables (`useStageLink`, `useHostRoomOptions`, `useHostSummary`, `useHostTransport`, `useHostSettingsDraft`, `useQueueSpotifyPlaylists`, `useQueueDragDrop`, `useHostRoomLifecycle`, `registerHostHubListeners`, plus `shallowRef` in `useHostQueue` & `useHostModeration`).
- **Vue Panels, Styles & Spec Split (`Musically.Web/src/`):** Refactored `HostView.vue` (`472` -> `334`L) and extracted `HostQueueRoundCard.vue`, `HostQueueTrackPickerModal.vue`, and `HostRevealPreviewCard.vue`; extracted `styles/host.css` (`180`L); replaced monolithic `core.spec.ts` (`1,220`L) & `views.spec.ts` (`1,744`L) with `src/__tests__/helpers/` + 12 focused spec files. Every non-frozen file in `Musically.Web/src/` is `<= 477` lines.
### Verified
- `oxlint` (`0` warnings, `0` errors across `89` files), `npm --prefix Musically.Web run build` (`vue-tsc` + `vite build`), `59/59` Vitest (`12` test files, up from `53`), `292/292` xUnit against live Postgres 17 (`musically_db_local`), `0` frozen-oracle diffs, and human Visual Floor sign-off (`VISUAL-OK 2026-12-13T12:12:00-06:00`).

---

**Archive:** Older entries are in [archive/changelog-history.md](../archive/changelog-history.md). Last archive sweep: session 11.
