# Project Changelog

> **Retention policy:** 7 most recent milestones live in this hot file; older entries roll to [`archive/changelog-history.md`](../archive/changelog-history.md) — see [`RETENTION_RUNBOOK.md`](RETENTION_RUNBOOK.md). Maintained by the Archivist at mission close.

## [#123] Slice 2 — Single Authoritative Grain Hydration & Recovery Store Collapse — 2026-12-17
### Changed
- **Single-Authority Grain Hydration (`RoomGrain`, `RoomGrainLifecycleHandler`, `RoomGrainEdgeHandler`, `IRoomGrain`):** Live rooms now hydrate solely from `room_snapshots` + tail `room_events` (`RoomSnapshotMapper.Restore` / `RoomEventStream.Replay`); removed join-time `dbSnapshot`/`RoomMusicSourceMetadata` parameter passing and `AttachFromSnapshot`, shared one `TryHydrateStateAsync()` seam across cold activation, joins, and `WakeRecoveredRoomAsync()`, and moved catch-up reveal broadcast + recovered playing-room bookkeeping into `TryHydrateRecoveredAsync`.
- **Lease-Only Recovery Store (`IRoomRecoveryStore`, `PostgresRecoveryQueryHelpers`, `InMemoryRoomRecoveryStore`, `RoomRecoveryService`):** `ClaimAbandonedActiveRoomsAsync` now expires stale rooms (`3h` Lobby / `65m` active) and atomically leases active room codes only (`IReadOnlyList<string>`), dropping all relational solve/round/player joins; `RoomRecoveryService` wakes each claimed grain via `IRoomGrain.WakeRecoveredRoomAsync()`.
- **Legacy Adapter Removal & Edge Cleanup (`Game/Recovery/`, `Game/State/Recovered/`, `Game/Engine/RoomStateHydration`, `Gateways/`, `Persistence/Rooms/`):** Deleted `RoomRecoveryHydrationHelper`, all `Recovered*` records, `RoomMusicSourceMetadata`, `CreateFromSnapshot`/`ApplyMusicSourceIfMissing`/`HydrateRoundPlans`/`SyncRoundPlanProgressFromRecovery`, and `fallbackTopPlayers`; `StageDisplayService.GetDisplayPlayersPageAsync` serves exclusively from the hydrated grain; `PostgresRoomQueryHelpers.ToMusicSource` / `InMemoryRoomSnapshotHelper.ToMusicSource` removed.
- **Docs, Tests & Tooling (`Musically.Tests/`, `.docs/`, `.agents/`):** Added `AtomicLeaseClaimAndWake_HydratesSingleRoomFromPersistedEventStream` and updated recovery/lease/join tests; reconciled ADR 9 addendum, ADR 11 Layer-0/Layer-2 records, `room-lifecycle.md` §3, `domain-knowledge.md`, `glossary.md`, `engine-layers.md`, and Postgres 19 wording; ships Brain-directed Mission Setup Option A tooling (`kilo.jsonc`, LFE skills, protocol docs, proposal).
### Verified
- `dotnet build Musically.sln --no-restore` (`0` warnings/errors), `dotnet test Musically.sln --no-restore` (**`357/357` passed**, `0` failed, `0` skipped; Postgres-gated suites execute in CI `postgres:19` on push), filtered `EngineArchitectureDagTests|SerializerIdMonotonicityTests` (**`21/21` passed**), `npm --prefix Musically.Web run lint:oxlint` (clean), `npm --prefix Musically.Web run build` (`190` modules clean), `npm --prefix Musically.Web test -- --run` (**`15/15` files, `69/69` passed**). Backend-only slice — `VISUAL-OK` N/A.

## [#123] Slice 1 — `RoomOptionsDto` Value-Object Embedding & `SchemaVersion = 1` Upcaster Foundation — 2026-12-17
### Changed
- **`RoomOptionsDto` Value-Object Embedding (`RoomRuntimeState`, `RoomCreatedEvent`, `RoomRuntimeSnapshot`, `RoomOptionsUpdatedEvent`, `CreateGameRoom`):** Embedded `RoomOptionsDto` directly as a normalized read-only property across the domain hierarchy — `RoomRuntimeState.Options` exposes 5 delegated read-only properties, `RoomCreatedEvent.Options` and `RoomOptionsUpdatedEvent.Options` carry the full contract, `RoomRuntimeSnapshot.Options` persists it, and `RoomEventStream` / `RoomCreationRuntimePlanner` / `RoomStateHydration` / `RoomGrainLifecycleHandler` pass it end-to-end. `DefaultSummaryDurationMs` unified to `10000` with `NormalizeOptions` clamping.
- **`SchemaVersion = 1` & Versioned Upcaster Pipeline (`RoomEventEnvelope`, `RoomRuntimeSnapshot`, `RoomEventSerializer`, `RoomSnapshotMapper`):** Both `RoomEventEnvelope` and `RoomRuntimeSnapshot` carry `CurrentSchemaVersion = 1`. `RoomEventSerializer.UpgradePayload()` and `RoomSnapshotMapper.UpgradeSnapshotPayload()` dispatch sequential `for`-loop upcaster pipelines with `< 1 || > CurrentSchemaVersion` guards and `NotSupportedException` on unmapped versions, so future schema bumps (`1 → 2 → ...`) are additive without tearing the event log.
- **`[Id(N)]` Monotonicity Enforcement (`Musically.Tests/Contracts/`):** An automated CI reflection test scans every `[GenerateSerializer]` contract across the assembly for contiguous, zero-based, monotonic `[Id(N)]` ordinals with zero duplicates or gaps, failing the build on violations.
- **Golden v1 Replay Fixtures (`Musically.Tests/Fixtures/`, `Musically.Tests/Game/GoldenReplayV1Tests.cs`):** Frozen v1 JSON event/snapshot replay fixtures validated through `RoomEventSerializer`, `RoomSnapshotMapper`, and `GameTapeReplayBuilder`, producing deterministic `GameTapeReplayDto` outputs.
### Verified
- `dotnet test Musically.sln` (**`356/356` passed**, `0` failed, `0` skipped), `npm --prefix Musically.Web test -- --run` (**`69/69` passed**), total **425 tests**, `0` failures. CI reflection `[Id(N)]` monotonicity test clean. Golden v1 replay fixtures round-trip PASS.

## [#43] Slice 4 — `3h`/`1h` Grace Windows, `Buffering` Song-Advance & Proactive `/host` Banner — 2026-12-14
### Changed
- **Stage-Matched Timeouts, `LastHostConnectionLostUtc` & `Buffering` Skip (`LifecycleOutcomes`, `RoomRuntimeState`, `RoundEndTransition`, `RoomGrainLifecycleHandler`):** Split `RoomLifecycleTimeoutOptions` to `BufferingTimeout` (`5m`), `PausedTimeout` (`1h`), `SummaryTimeout` (`1h`), and `LobbyTimeout` (`3h`); tracked `LastHostConnectionLostUtc` via `HostOrDisplayDisconnectedEvent` / `RoomSnapshot` (leaving `HostDisconnectedAtUtc` solely for `Playing`'s `3s` auto-pause); and changed `EvaluateInactivityTimeout` to `InactivityTimeoutOutcome` so `Buffering` (`5m`) advances via `RoundEndTransition.TransitionToRoundSummary(..., countAsPlayedSong: false)` without inflating `SongsPlayed` while refreshing `LastActivityUtc` cleanly.
- **State-Matched Guard, Proactive `/host` Banner & Crash-Recovery Alignment (`RoomLifecycleService`, `RoomRecoveryService`, `GameHub`, `Musically.Web`):** Added `IRoomGrain.GetHostRoomActivityAsync()`, `ActiveHostRoomDto`, and `[Authorize] GetActiveHostRoom()` / `CloseOpenHostRoom(roomCode)` on `GameHub` (pinned in `WireContractSnapshotTests.cs`); bumped `RoomRecoveryService` to `65m` active and `3h` lobby; and updated `useHostRoomLifecycle.ts` + `HostView.vue` + `HostActiveRoomConflictBanner.vue` to check for open rooms on `/host` load (**Open Room {code}** + **Close Room {code}** / **End Existing Room & Create New**).
### Verified
- `dotnet test Musically.sln --no-restore` (**`352/352` passed**, `0` warnings/errors, `0` skipped; `MUSICALLY_TEST_DB` unset locally — Postgres 19 runs in CI), `npm --prefix Musically.Web run lint:oxlint` (`0` warnings, `0` errors across `99` files), `vue-tsc --build` + `vite build` (`190` modules clean), `vitest run --run` (**`15/15` files, `69/69` passed**), and Visual Sign-off `VISUAL-OK`.

## [#43] Slice 3 — Prior-Room Cleanup, Bounded Crash Recovery & Host Conflict UI — 2026-12-14
### Changed
- **Prior-Room Cleanup & Active-Host Conflict Guard (`IRoomGrain`, `IRoomLifecycleStore`, `RoomLifecycleService`, `GameHub`):** Added `IRoomGrain.HasActiveHostConnectionAsync()` and `IRoomLifecycleStore.GetOpenRoomCodesByHostAsync(Guid, ...)`; updated `RoomLifecycleService.CreateRoomAsync` to silently close unattached prior rooms first (even before evaluating conflicts), reject with `ACTIVE_HOST_ROOM:{code}:{msg}` when an active host room exists (`!replaceExistingRoom`), and replace active prior rooms once playlist resolution succeeds when `replaceExistingRoom: true`. Updated `PostgresRoomLifecycleStore.FinishRoomAsync` to close started-only `rounds` (`started_at_utc IS NOT NULL AND ended_at_utc IS NULL`), preserving unstarted/`SongsPlayed == 0` exclusion; exposed `[Authorize] ReplaceAndCreateGameRoom(...)` alongside 7-arg `CreateGameRoom(...)` in `GameHub`, `.docs/domain/signalr-hub.md`, and `WireContractSnapshotTests.cs`.
- **Bounded Recovery Expiration (`IRoomRecoveryStore`, `RoomRecoveryService`, `PostgresRecoveryQueryHelpers`, `InMemoryRoomRecoveryStore`):** Passed `MaxActiveAbandonmentThreshold` (`30m`) and `MaxLobbyAbandonmentThreshold` (`60m`) from `RoomRecoveryService`, expiring stale `Lobby` (`> 60m`) and dead active rooms (`> 30m`) directly to `Finished` (plus unended started `rounds` via CTE in Postgres and `TimeProvider`-backed parity in `InMemoryRoomRecoveryStore` + `InMemoryStoreBundle`).
- **Host Conflict Prompt & Tests (`HostActiveRoomConflictBanner.vue`, `HostSetupPanel.vue`, `HostView.vue`, `RoomPriorCleanupAndEvictionTests.cs`, `hostActiveRoomConflict.spec.ts`):** Extracted `HostActiveRoomConflictBanner.vue` (`<= 480`L preserved in `HostSetupPanel.vue`), wired `activeHostConflict` recovery/replace actions through `hostHubRpc.ts` and `useHostRoomLifecycle.ts`, and verified unattached auto-finish, active-host conflict + replace, bounded expiration, post-`Finished` grain deactivation without waking finished grains on Replay/guest-claim, and `/host` conflict UI.
### Verified
- `dotnet test Musically.sln --no-restore` (**`351/351` passed**, `0` failed, `0` skipped; `MUSICALLY_TEST_DB` unset locally — Postgres 19 suite runs on PR CI), `npm --prefix Musically.Web run lint:oxlint` (`0` warnings, `0` errors across `99` files), `vue-tsc --build` + `vite build` (`190` modules clean), `vitest run --run` (**`15/15` files, `68/68` passed**), and Visual Sign-off `VISUAL-OK`.

## [#43] Slice 2 — Uniform `* -> Finished`, Zero-Song Gate, Stage Timeouts & Host Close/End UI — 2026-12-14
### Changed
- **Uniform `* -> Finished` & Zero-Song Exclusion (`RoomStateMachine`, `RoomRuntimeState`, `LifecycleOutcomes`, `UserSyncService`, `RoomReplayService`):** Permitted `Lobby -> Finished`, generalized `RoomRuntimeState.FinishGame()`, `LifecycleDecisions.DecideFinishGame`, and `RoomLifecycleEventApplier.ApplyGameFinished` for all non-`Finished` states, tracked `SongsPlayed` (skipping round rollups and unplayed buffering track titles when `SongsPlayed == 0`), and excluded zero-song rooms (`SongsPlayed == 0` / unstarted `rounds`) from career `GamesPlayed` and `RoomReplayService`.
- **Stage Inactivity Timeouts & Disconnected `Paused` Heartbeats (`RoomEventReducer`, `RoomSnapshot`, `RoomGrain`, `RoomGrainLifecycleHandler`):** Added `LastActivityUtc` (persisted via backward-compatible `RoomSnapshot` fields and refreshed on genuine user/gameplay events), registered `RoomLifecycleTimeoutOptions` (`5m` `Buffering`, `15m` `Paused`, `60m` `Lobby`/manual `Summary`, `15s` check interval), armed a `KeepAlive = true` inactivity `IGrainTimer` on `RoomGrain`, and stopped `RequiresHeartbeatPersistence` when `Paused` has zero hosts.
- **Host Close/End Controls & Tests (`useHostTransport.ts`, `HostView.vue`, `Musically.Tests/`, `Musically.Web/`):** Removed the summary-only guard on `handleFinishGame`, exposed **Close Room** (`Lobby`, 1-click) and **End Game** (mid-game inline `role="alertdialog"` confirm) in `HostView.vue`, and added backend + Vitest coverage (`RoomInactivityAndFinishTests`, `hostEndControls.spec.ts`, `PostgresUserSyncTests` zero-song assertion).
### Verified
- `dotnet test Musically.sln --no-restore` (**`347/347` passed**, `0` failed, `0` skipped; `MUSICALLY_TEST_DB` unset locally — CI Postgres suite runs on PR), `npm --prefix Musically.Web run lint:oxlint` (`0` warnings, `0` errors across `97` files), `vue-tsc --build` + `vite build` (`188` modules clean), `vitest run --run` (**`14/14` files, `66/66` passed**), and Visual Sign-off `VISUAL-OK 2026-12-14T19:22:30-06:00`.

## [#43] Slice 1 — Layer 3 → Layer 1/2 Mutation Boundary & IL Guard — 2026-12-14
### Changed
- **Layer `1`/`2` Mutation Boundary (`GameFlowDecisions`, `RoomCreationRuntimePlanner`, `LifecycleOutcomes`, `Grains/`):** Moved `RoundStartedEvent` emission + host credential backfill (`CommitStartedRoundAsync`) out of `RoomGrainRoundHandler` into pure Layer `2` `GameFlowDecisions.DecideCommitStartedRound(...)` (`CommitStartedRoundDispatch`); moved `HostJoinedEvent` emission into Layer `1` `RoomCreationRuntimePlanner.CreateRuntimeState(...)`; extracted `BindJoinedPlayer` duplicate-name validation (preserving returning disconnected player reclaim on matching `playerSessionId`), `PlayerJoinedEvent`, and sync snapshot build into Layer `1` `LifecycleDecisions.DecideJoinPlayer(...)`.
- **Automated IL Guard & Unit Tests (`EngineArchitectureDagTests.cs`, `IlMutationCallScanner.cs`, `GrainMutationBoundaryTests.cs`):** Added pure BCL CIL opcode/method-token scanning across declared and compiler-generated nested async/closure methods under `Musically.API.Game.Grains` banning direct calls to `RoomRuntimeState.RecordAndApplyEvent` / `RecordAndApplyEvents`, plus positive sync/async detection self-test and pure Layer `1`/`2` mutation boundary tests; documented `#43` room lifecycle specs in `.docs/domain/room-lifecycle.md` and `.docs/architecture/engine-layers.md`.
### Verified
- `dotnet test Musically.sln --no-restore` (**`344/344` passed**, `0` failed, `0` skipped — InMemory & unit suites including `23/23` DAG + `GrainMutationBoundaryTests`; `MUSICALLY_TEST_DB` unset on zero-SQL slice), `npm --prefix Musically.Web run lint:oxlint` (`0` warnings, `0` errors across `96` files), `vue-tsc --build` + `vite build` (`188` modules clean), and `vitest run --run` (**`13/13` files, `64/64` passed**).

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

---

**Archive:** Older entries are in [archive/changelog-history.md](../archive/changelog-history.md). Last archive sweep: session 22.
