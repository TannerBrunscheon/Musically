# Project Changelog

> **Retention policy:** 7 most recent milestones live in this hot file; older entries roll to [`archive/changelog-history.md`](../archive/changelog-history.md) — see [`RETENTION_RUNBOOK.md`](RETENTION_RUNBOOK.md). Maintained by the Archivist at mission close.

## [#75] Slice 5 — Post-Game Replay Viewer (`ReplayView.vue`) & Finished "Watch Replay" Button — 2026-12-14
### Changed
- **Frontend Replay Types, Client & Pure Frame Folding (`Musically.Web/src/`):** Added `types/replay.ts` (`GameTapeEventKind = 0..10`, `ReplayTimelineSegment`, `ReplayTimelineMarker`), anonymous `fetchRoomReplay` (`services/replayApi.ts`), pure deterministic `deriveReplayFrame`, `countPlayedRounds`, `buildReplaySegments`, and `buildReplayMarkers` (`utils/replayFrame.ts` reusing `applyRevealsToDualMasks` from `maskUtils.ts`), reactive `useRoomReplay.ts` (`1x / 2x / 4x`, `AbortController` + timer disposal), and shared `useReplayNavigation.ts`.
- **Replay View, Route & Finished Entry (`views/ReplayView.vue`, `HostAdminMonitorPanel.vue`, `PlayerSummaryPanel.vue`):** Registered `/replay/:roomCode` in `router/index.ts`, built `ReplayView.vue` (`436`L, composing `RevealBoard.vue` & `LeaderboardPanel.vue`, clean badge-free header showing actual `playedRoundsCount` for `#48` compatibility, clickable colored song/break segment bars + round-end markers, full-height dark `Timeline Feed`, and `409`/`404` states), and added a compact **Watch Replay** CTA exclusively on `RoomStatus.Finished` screens.
- **Follow-Up Backlog Cards:** Created GitHub Issues `#91` (*Full-App WCAG 2.2 AA Accessibility Audit & Remediation*, `Todo`) and `#92` (*Post-Song & Post-Round Top-3 Podium Leaderboard Rework (`2-1-3` Reveal)*, `Todo`). Closed **ADR 9** (`Accepted`) in `.docs/architecture/architecture-decisions.md`.
### Verified
- `npm --prefix Musically.Web run lint:oxlint` (`0` warnings/errors across `96` files), `npm --prefix Musically.Web run build` (`vue-tsc --build` + `vite build` clean), `npm --prefix Musically.Web test -- --run` (`13` files, `64/64` passed including `replay.spec.ts` & `router.spec.ts`), `dotnet build Musically.sln --no-restore` (`0` warnings/errors), `dotnet test` (`310/310` passed), and Brain Visual Floor sign-off (`VISUAL-OK 2026-12-14T09:40:36-06:00`).

## [#75] Slice 4 — Deterministic Game Tape Replay Builder & `GET /api/rooms/{roomCode}/replay` — 2026-12-14
### Changed
- **Public Replay Contracts (`Musically.API/Contracts/Replay/ReplayContracts.cs`):** Added `GameTapeEventKind`, `GameTapeEventDto`, `GameTapeRoundDto`, and `GameTapeReplayDto` under `Musically.API.Contracts.Replay` (preserving frozen SignalR wire types in `Musically.API.Contracts`; omitting `playerSessionId`, `email`, `userId`, tokens, and `playbackUri`).
- **Pure Layer `0` Tape Builder (`Game/Events/`):** Extracted `RoomEventStream.CreateInitialState` and added `GameTapeReplayBuilder` (`375`L) + `GameTapeAccumulator` (`128`L) to left-fold `RoomEventEnvelope` streams through `RoomEventReducer.Apply`, ignore raw `CharRevealedEvent` entries, deterministically derive character reveals from `RoundStartedEvent.RevealSeed` + `ComputeEffectiveElapsedMs` across pauses and forward/backward drift, and snapshot cumulative `PlayerSummaryDto` leaderboards.
- **Layer `3` Service, Status Store & Endpoint (`Game/Replay/`, `Persistence/RoomState/`, `Controllers/`):** Added `GetRoomStatusAsync` to `IRoomLifecycleStore` (`Postgres`, `InMemory`, `Guarded`), implemented `RoomReplayOutcomes` (`union RoomReplayLookupOutcome`) + `RoomReplayService` (Layer `3`, registered in DI & `EngineArchitectureDagTests`), and exposed `[AllowAnonymous] GET /api/rooms/{roomCode}/replay` (`RoomsReplayController`: `200`, `409` active, `404` missing or unavailable).
- **Tests (`Musically.Tests/`):** Added `GameTapeReplayBuilderTests` (`5` tests covering live-vs-persisted parity, backward/forward drift, crash-recovered tail+prefix merge, pre-`V11` unavailable fallback, and redaction) and `RoomReplayIntegrationTests` (`2` `WebApplicationFactory` tests covering InMemory status gating & cold post-restart Postgres 17 `room_events` reload).
### Verified
- `MUSICALLY_TEST_DB=... dotnet test Musically.sln --no-restore` (**`310/310` passed against Postgres 17 + Flyway `V11`**, `0` failed, `0` skipped), `npm --prefix Musically.Web run lint:oxlint` (`0` warnings/errors on `89` files), `npm --prefix Musically.Web run build` (clean), and `npm --prefix Musically.Web test -- --run` (`60/60` passed across `12` files).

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

---

**Archive:** Older entries are in [archive/changelog-history.md](../archive/changelog-history.md). Last archive sweep: session 11.
