---
phase: architect
step: 3_slices
status: complete
timestamp: 2026-12-16T22:06:30-06:00
source: .plans/02_prd.md
total_slices: 5
approved_by_human: true
---

> **Deferral policy (Brain):** no separate deferral cards. Non-blocking findings are cleaned up within their slice whenever possible; a genuine deferral is folded into the trailing **Slice 5: Deferral Sweep** of this same issue and tracked in the `<!-- lfe-slice-tracker -->` comment. `#126` (created by mistake as a standalone deferral issue) was closed — deferrals live here, inside `#123`.

# Vertical Slices — `#123`: Event & Snapshot Schema Versioning, Replay Compatibility & Legacy Adapter Cleanup

## Slice 1: `RoomOptionsDto` Value-Object Embedding & `SchemaVersion = 1` Upcaster Foundation
- **Type**: AFK
- **Blocked by**: None
- **User stories covered**: 2, 3
- **Acceptance criteria**:
  - [ ] `RoomOptionsDto` is embedded directly as a value object on `RoomRuntimeState`, `RoomCreatedEvent`, `RoomRuntimeSnapshot`, and `CreateGameRoom` requests, with `DefaultSummaryDurationMs` unified to `10000`.
  - [ ] `RoomEventSerializer` and `RoomSnapshotMapper` enforce `CurrentSchemaVersion = 1` and route payloads through a versioned upcaster pipeline supporting future schema bumps (`1 -> 2 -> ...`).
  - [ ] An automated CI reflection test verifies that every `[GenerateSerializer]` contract uses contiguous/monotonic `[Id(N)]` ordinals with zero duplicates or gaps.
  - [ ] Frozen v1 golden JSON replay fixtures exist and pass through `RoomEventSerializer`, `RoomSnapshotMapper`, and `GameTapeReplayBuilder`, producing deterministic `GameTapeReplayDto` outputs.

## Slice 2: Single Authoritative Grain Hydration & Recovery Store Collapse
- **Type**: AFK
- **Blocked by**: Slice 1
- **User stories covered**: 1
- **Acceptance criteria**:
  - [ ] `IRoomRecoveryStore.ClaimAbandonedActiveRoomsAsync` (both Postgres and InMemory implementations) returns only claimed room code strings for atomic lease ownership, and `RoomRecoveryService` wakes grains solely via `IRoomGrain.WakeRecoveredRoomAsync()`.
  - [ ] Legacy relational recovery types and snapshot-attachment adapters (`RoomRecoveryHydrationHelper`, `Game/State/Recovered/*`, `RoomStateHydration.CreateFromSnapshot`, `ApplyMusicSourceIfMissing`, `RoomMusicSourceMetadata`, `AttachFromSnapshot`, `fallbackTopPlayers`) are removed.
  - [ ] `RoomMembershipService` and `StageDisplayService` no longer pass `dbSnapshot` or `RoomMusicSourceMetadata` into grain join calls, and `StageDisplayService.GetDisplayPlayersPageAsync` serves exclusively from the hydrated grain without a relational roster fallback.
  - [ ] `PostgresRoomQueryHelpers` and `PostgresRecoveryQueryHelpers` are slimmed to remove heavy relational solve/round joins, and Postgres recovery/stage integration tests verify atomic lease claiming alongside event/snapshot grain hydration.

## Slice 3: Legacy Broadcast, Mask, Hub RPC & `Song`/`GameRound` Hierarchy Cleanup (Full-Stack)
- **Type**: AFK
- **Blocked by**: Slice 1
- **User stories covered**: 3, 4
- **Acceptance criteria**:
  - [ ] `IGameClient.RoundEnded`, `RoundEndTransition.legacyTop15`, frontend `applyRoundEnded`, `RoomSyncSnapshotDto.CurrentMask`, `RoomSyncSnapshotDto.HasSolvedCurrentRound`, `GetCurrentMask()`, single-target `RevealScheduleBuilder.Build(...)`, `GameTapeRoundDto.RoundNumber` fallback, and legacy `[5, 20]` / `10-round` defaults in `maskUtils.ts` are removed.
  - [ ] `PlayerSummaryDto.LastRoundPoints` is renamed to `LastSongPoints` across all backend contracts, engine projections, tests, and Vue frontend consumers.
  - [ ] `GameHub.CreateRoom`, `GameHub.SetAutoAdvance`, and `GameHub.StartNextSong` are removed; `GameHub`, `Musically.Web` RPC clients, and Vitest hub tests standardize on `CreateGameRoom`, `UpdateRoomOptions`, and `StartNextRound`.
  - [ ] A codebase-wide audit across backend, frontend, and test projects confirms no remaining pre-`GameRound` `Song`/`GameRound`/`Game` naming stragglers violate `CONTEXT.md`.

## Slice 4: Engine Projection Split, Group Boundary & Pre-Orleans Test Alignment
- **Type**: AFK
- **Blocked by**: Slice 2, Slice 3
- **User stories covered**: 4
- **Acceptance criteria**:
  - [ ] `RoomStateProjections.cs` is split into `RoomLeaderboardProjections.cs` and `RoomSyncProjections.cs`, with every file in `Musically.API/Game/**` below the 500-line ceiling and `EngineArchitectureDagTests` passing.
  - [ ] `GameGroupNames` is restricted strictly to SignalR group-name construction, with domain callers routing through `RoomDomainRules`.
  - [ ] The four stale pre-Orleans test files in `Musically.Tests/Game/` are renamed to match current Orleans/Engine services and `Musically.Tests/Game/README.md` is updated in sync.
  - [ ] Full backend (`dotnet build`, `dotnet test` on InMemory & Postgres 17) and frontend (`lint:oxlint`, `npm run build`, `vitest`) suites pass cleanly after all changes.

## Slice 5: Deferral Sweep (trailing)
- **Type**: AFK
- **Blocked by**: Slice 4
- **User stories covered**: 4
- **Purpose**: collect and resolve every non-blocking finding deferral accumulated by Slices 2–4 **inside this issue** — never as a separate card. The `<!-- lfe-slice-tracker -->` comment on `#123` carries the running checklist.
- **Acceptance criteria**:
  - [ ] Slice 2 deferrals are resolved:
    - Host join/recover relational snapshot reads (`PostgresRoomMembershipStore.cs:32-34,85-89`) slimmed to auth-only or removed.
    - Dead relational display-roster adapters (`IRoomRosterReader.GetDisplayPlayersPageAsync` + Postgres/InMemory impls) removed, with `PostgresRoomDirectoryAndStageTests` coverage re-anchored to grain-backed pagination.
    - Player-join relational fields feeding `DecideJoinPlayer` (`LifecycleOutcomes.cs:129-143`) verified against single-authority hydration and slimmed if unused.
    - Unused `CheckDisplayJoinAsync` / `RequiresDbLoad` removed or repurposed.
    - `WakeRecoveredRoomAsync` silent no-op (`RoomGrain.cs:376-380`) gains logging/metrics or an explicit outcome.
  - [ ] Any deferrals surfaced by Slices 3–4 are appended to the tracker checklist and resolved in this sweep.
  - [ ] Full backend (`dotnet build`, `dotnet test` InMemory & Postgres 17) and frontend (`lint:oxlint`, `npm run build`, `vitest`) suites pass cleanly.
  - [ ] Every checkbox in the running deferral checklist on the `#123` tracker comment is checked before the issue is allowed to close.
