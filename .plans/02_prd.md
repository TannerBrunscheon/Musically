---
phase: architect
step: 2_prd
status: complete
timestamp: 2026-12-16T22:02:30-06:00
source: .plans/01_grill_summary.md
---

# PRD — `#123`: Event & Snapshot Schema Versioning, Replay Compatibility & Legacy Adapter Cleanup

## Problem Statement
The Musically codebase currently carries two overlapping room hydration paths (event/snapshot sourcing in `RoomGrain` vs. relational recovery rows), dual broadcast/mask formats (`RoundEnded` vs. `StageSummaryUpdated`, single-target `CurrentMask` vs. `RevealTargetMode` schedules), superseded Hub RPCs (`CreateRoom`, `SetAutoAdvance`, `StartNextSong`), pre-`GameRound` naming stragglers (`LastRoundPoints`, `RoundNumber` fallback), and no automated schema upcasting or `[Id(N)]` wire-stability guardrails. Leaving these compatibility shims in place before production launch slows down upcoming feature cards (`#121` Game-Wide Rules, `#55`, `#56`, `#67`, `#122`) and risks silent replay or Orleans serialization breakage once live rooms exist.

## Solution
Establish a single, clean `SchemaVersion = 1` event/snapshot foundation with zero legacy compatibility shims:
1. Make `room_snapshots` + `room_events` grain hydration the sole live room recovery path, collapsing relational recovery row assembly into lightweight lease claims.
2. Add a production `SchemaVersion` upcaster pipeline in event/snapshot serialization, automated `[Id(N)]` wire-monotonicity CI checks, frozen v1 replay golden fixtures, and embedded `RoomOptionsDto` value-object propagation (with `SummaryDurationMs = 10000`).
3. Remove legacy dual-format broadcasts, single-target mask fallbacks, superseded Hub RPCs, and pre-`GameRound` naming stragglers across backend, SignalR/HTTP contracts, frontend, and tests.
4. Perform targeted engine-layer cleanups (splitting oversized projections, slimming persistence helpers, aligning test names and docs).

## User Stories
1. As a **developer / maintainer**, I want a single authoritative grain hydration path (`room_snapshots` + `room_events`), so that adding new game features only requires updating the event-sourced domain model rather than dual relational adapters.
2. As a **developer / operator**, I want explicit `SchemaVersion` upcasters, frozen v1 golden replay tests, and CI `[Id(N)]` monotonicity checks, so that future schema evolutions never break live Orleans grains or historical `GameTapeReplay` playback.
3. As a **host / player**, I want `RoomOptionsDto` embedded cleanly as a single value object with unified `10000 ms` summary pacing and clean `Song` / `GameRound` / `Game` terminology, so that game behavior and UI state are consistent everywhere.
4. As a **developer**, I want superseded Hub RPCs, dual broadcasts, and stale pre-Orleans test names removed, so that the codebase stays modular, readable, and under the 500-line engine file ceiling.

## Implementation Decisions

### Modules Built / Modified
- **Event & Snapshot Serialization (`Game/Events`)**:
  - Introduce `CurrentSchemaVersion = 1` and a versioned upcaster pipeline (`SchemaVersion` dispatch) in event serialization and snapshot mapping.
  - Embed `RoomOptionsDto` as a value object on `RoomCreatedEvent` and `RoomRuntimeSnapshot`.
  - Add frozen v1 golden JSON fixtures for `GameTapeReplayBuilder`.
- **Grain Hydration & Edge Services (`Game/Grains`, `Gateways`, `Persistence/RoomState`)**:
  - Make `RoomGrain` activation (`room_snapshots` + `room_events`) the sole hydration path; remove `AttachFromSnapshot`, `RoomRecoveryHydrationHelper`, `Game/State/Recovered/*`, `RoomStateHydration.CreateFromSnapshot`, `ApplyMusicSourceIfMissing`, `RoomMusicSourceMetadata`, and `fallbackTopPlayers`.
  - Slim `IRoomRecoveryStore.ClaimAbandonedActiveRoomsAsync` (and its Postgres/InMemory implementations) to return only claimed room codes for lease ownership; `RoomRecoveryService` only wakes grains.
  - Remove `dbSnapshot` / `musicSource` parameters from host/display join gateways and remove the `GetDisplayPlayersPageAsync` relational fallback.
  - Slim `PostgresRoomQueryHelpers` and `PostgresRecoveryQueryHelpers`.
- **Engine Projections & Domain Rules (`Game/State`, `Game/Shared`, `Game/Stage`, `Hubs`)**:
  - Split `RoomStateProjections` into `RoomLeaderboardProjections` and `RoomSyncProjections` (keeping all engine files under 500 lines).
  - Embed `RoomOptionsDto Options` in `RoomRuntimeState` and unify `DefaultSummaryDurationMs = 10000`.
  - Remove `RoundEndTransition` legacy top-15 projection, `GetCurrentMask()`, single-target `RevealScheduleBuilder.Build(...)`, and keep `GameGroupNames` strictly for SignalR group names (callers use `RoomDomainRules`).
- **Hub, Contracts & Frontend (`Contracts`, `Hubs`, `Musically.Web`)**:
  - Remove `IGameClient.RoundEnded`, `RoomSyncSnapshotDto.CurrentMask`, `RoomSyncSnapshotDto.HasSolvedCurrentRound`, and `GameTapeRoundDto.RoundNumber` fallback.
  - Rename `PlayerSummaryDto.LastRoundPoints` -> `LastSongPoints` across backend and Vue consumers.
  - Remove `GameHub.CreateRoom`, `GameHub.SetAutoAdvance`, and `GameHub.StartNextSong`; standardize on `CreateGameRoom(RoomOptionsDto)`, `UpdateRoomOptions`, and `StartNextRound`.
  - Remove `applyRoundEnded` and legacy `[5, 20]` / `10-round` mask defaults in `Musically.Web`.
  - Audit backend, frontend, and test suites for any remaining `Song` / `GameRound` / `Game` hierarchy naming stragglers.
- **Test Suites & Architecture Guards (`Musically.Tests`)**:
  - Add CI reflection test enforcing monotonic `[Id(N)]` on all `[GenerateSerializer]` contracts.
  - Add frozen v1 golden replay fixture test suite.
  - Update recovery store tests to assert atomic room-code lease claiming.
  - Rename the 4 stale pre-Orleans test files in `Musically.Tests/Game` to match current Orleans/Engine services and sync `Musically.Tests/Game/README.md`.

### Architectural & Schema Decisions
- **Clean `SchemaVersion = 1` Baseline:** Because production has not launched yet, pre-cutover `test` database rows may be wiped rather than carrying pre-v1 migration adapters.
- **Hot-Path & DAG Compliance:** All changes preserve the 4-layer engine DAG (`Kernel -> Shared -> Feature -> Host`), zero sync DB I/O on SignalR turns, and `< 1 KB` / `< 4 KB` SignalR payload budgets.

## Testing Decisions
- **Contract Wire Safety:** Automated reflection test verifying every `[GenerateSerializer]` type uses contiguous/monotonic `[Id(N)]` values with no gaps or duplicates.
- **Replay Determinism:** Golden-file unit test feeding frozen v1 JSON `room_events` / `room_snapshots` through `RoomEventSerializer`, `RoomSnapshotMapper`, and `GameTapeReplayBuilder` to assert exact `GameTapeReplayDto` output.
- **Recovery & Lease Atomicity:** Postgres + InMemory tests verifying concurrent `ClaimAbandonedActiveRoomsAsync` claims return disjoint room codes and `RoomGrain` hydrates full state from `room_snapshots` + `room_events`.
- **Frontend & Hub Parity:** Vitest suites (`gameHubClient.spec.ts`, store/mask tests) + `npm run lint:oxlint` + `npm run build` verifying updated RPC names (`CreateGameRoom`, `UpdateRoomOptions`, `StartNextRound`) and `LastSongPoints` contract mapping.
- **Full Regression Gate:** `dotnet build Musically.sln`, `dotnet test Musically.sln` (InMemory + Postgres 17), `npm --prefix Musically.Web test -- --run`, `npm --prefix Musically.Web run lint:oxlint`, and `npm --prefix Musically.Web run build`.

## Out of Scope
- Implementing `#121` new game-wide rules presets or fields beyond embedding the existing `RoomOptionsDto` cleanly with `SummaryDurationMs = 10000`.
- Implementing `#49`, `#55`, `#56`, `#57`, `#67`, `#68`, `#69`, `#92`, `#122`, or `#28`.
- Migrating/preserving pre-cutover local/test `room_events` rows created prior to `SchemaVersion = 1`.
