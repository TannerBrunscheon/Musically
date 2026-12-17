# Grill Summary — `#123`: Event & Snapshot Schema Versioning, Replay Compatibility & Legacy Adapter Cleanup

- **Issue:** `#123` (`priority:high`, `Task`)
- **Branch:** `core/123-schema-versioning-legacy-cleanup`
- **Phase:** `1` — Discovery (`/lfe-grill-with-docs`)
- **Author:** Architect
- **Complexity:** Major Architectural Change

---

## Resolved Design Decisions

### 1. Single Authoritative Grain Hydration Path (`Q1 -> A`)
- `RoomGrain.OnActivateAsync` (`TryHydrateRecoveredAsync` via `room_snapshots` + `room_events`) becomes the **sole authoritative hydration path** for all live rooms.
- **Slim `IRoomRecoveryStore.ClaimAbandonedActiveRoomsAsync`:** Return only claimed `IReadOnlyList<string>` room codes (lease ownership only), so `RoomRecoveryService` only wakes `IRoomGrain.WakeRecoveredRoomAsync()`.
- **Delete legacy relational hydration & adapters:**
  - `RoomRecoveryHydrationHelper` (282 lines), `Game/State/Recovered/*`
  - Heavy SQL row/solve re-assembly in `PostgresRecoveryQueryHelpers` and `InMemoryRoomRecoveryStore`
  - `RoomStateHydration.CreateFromSnapshot`, `ApplyMusicSourceIfMissing`, `RoomMusicSourceMetadata`, `AttachFromSnapshot`, `fallbackTopPlayers`
  - `dbSnapshot` / `musicSource` arguments on `RoomMembershipService` (`BindJoinedHostAsync`) and `StageDisplayService` (`JoinRoomAsDisplayAsync`)
  - `roomRoster.GetDisplayPlayersPageAsync(...)` fallback in `StageDisplayService.GetDisplayPlayersPageAsync` (grain is guaranteed hydrated by `OnActivateAsync`)
- **Tests:** Update `PostgresRoundAndRecoveryStoreTests` and `PostgresRoomDirectoryAndStageTests` to assert atomic lease claiming (by `RoomCode`) + event/snapshot hydration rather than `RecoveredRoomRecord` relational fields.

### 2. Schema Versioning Baseline, Upcasters & `RoomOptionsDto` Embedding (`Q2 -> A`)
- **Baseline:** Establish **`SchemaVersion = 1`** as the clean v1 baseline (no pre-prod migration shims needed; pre-cutover `test` DB rows can be wiped cleanly).
- **Production Upcaster Pipeline:** Wire explicit `SchemaVersion` upcasting in `RoomEventSerializer` and `RoomSnapshotMapper` (`1 -> 2 -> ...` ready), backed by **frozen v1 JSON golden replay fixtures** for `GameTapeReplayBuilder`.
- **Wire Stability Guard:** Add an automated CI test enforcing monotonic `[Id(N)]` ordering/non-reuse on all `[GenerateSerializer]` contracts.
- **Value-Object Embedding:** Embed `RoomOptionsDto Options` cleanly across `RoomRuntimeState`, `RoomCreatedEvent`, `RoomRuntimeSnapshot`, and `CreateGameRoom` requests, unifying `SummaryDurationMs = 10000` ahead of `#121`.

### 3. Legacy Broadcasts, Mask Fields & `LastSongPoints` Cleanup (`Q3 -> A`)
- Remove `RoundEndTransition.legacyTop15`, `IGameClient.RoundEnded`, and frontend `applyRoundEnded`.
- Remove `RoomSyncSnapshotDto.CurrentMask` and `HasSolvedCurrentRound`, `GetCurrentMask()`, and single-target `RevealScheduleBuilder.Build(...)`.
- Remove pre-`GameRound` `RoundNumber` fallback alongside `GameRoundNumber` on `GameTapeRoundDto`, and remove legacy `[5, 20]` / `10-round` defaults in `Musically.Web/src/utils/maskUtils.ts`.
- Rename `PlayerSummaryDto.LastRoundPoints` -> **`LastSongPoints`** across API + Vue (`Song` = track, `GameRound` = multi-song round per `CONTEXT.md`).

### 4. `GameHub` Consolidation & Song/Round/Game Hierarchy Audit (`Q4 -> A`)
- Consolidate superseded `GameHub` RPCs across `GameHub`, `Musically.Web/src/services/hub/*`, and `gameHubClient.spec.ts`:
  - Remove `GameHub.CreateRoom` -> standardize on `CreateGameRoom` (accepting `RoomOptionsDto`).
  - Remove `GameHub.SetAutoAdvance` -> standardize on `UpdateRoomOptions`.
  - Collapse `StartNextSong` + `StartNextRound` onto **`StartNextRound`**.
- **Cross-Cutting Audit Requirement:** Audit `Musically.API`, `Musically.Web`, and `Musically.Tests` for any remaining pre-`GameRound` `Song` / `Round` / `Game` naming stragglers and align them with `CONTEXT.md`.

### 5. Engine-Layer Boy Scouts, Test Renames & `/lfe-boot` Skill Edits (`Q5 -> A`)
- **Split `RoomStateProjections.cs` (`480` lines):** Split into `RoomLeaderboardProjections.cs` + `RoomSyncProjections.cs` to stay well under the 500-line ceiling.
- **Persistence & Group Helpers:** Slim `PostgresRoomQueryHelpers` (`ToMusicSource` / `BuildSnapshot`) & `PostgresRecoveryQueryHelpers`; keep `GameGroupNames` strictly for SignalR group names (callers use `RoomDomainRules`).
- **Test File Renames:** Rename the 4 stale pre-Orleans test files in `Musically.Tests/Game/` (`RoomTickProcessorTests.cs`, `SummaryAutoAdvanceServiceTests.cs`, `PlaybackCoordinatorTests.cs`, `GuessEvaluationServiceTests.cs`) to match current Orleans/Engine services and sync `Musically.Tests/Game/README.md`.
- **Protocol Files:** Include the 2 `/lfe-boot` edits (`.agents/skills/lfe-boot/SKILL.md` and `LLM_AGENT_GUIDE.md` for `gh issue develop` branch linking) in this branch's first commit.

---

## Next Step
Proceed to **Phase 1, Step 2 (`/lfe-to-prd`)** to generate `.plans/02_prd.md`.
