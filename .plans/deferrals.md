---
phase: architect
step: deferrals
status: complete
timestamp: 2026-12-17T18:45:00-06:00
source: .plans/critique.md (Cycle 2), PR #125 body
slice: 5
---

# Running Deferrals — `#123`

> Single append-only deferral sink (see `.docs/protocol/COORDINATION_FILES.md` § `deferrals.md`). No standalone deferral cards; items roll into the trailing **Slice 5: Deferral Sweep** unless flagged `structural` (Brain-approved new issue only). Written by Builder/Inspector/Archivist; triaged by `/lfe-architect` at each slice start.

## Slice 2

- [ ] **Host join/recover relational snapshot reads** — `Musically.API/Persistence/Rooms/Postgres/PostgresRoomMembershipStore.cs:32-34,85-89` still builds `RoomSyncSnapshotDto` on host join + token recover while gateways use/discard it. surfaced by Inspector (2026-12-17) — reason: contract/test-wide change, deferred under minimal-fix rule.
- [ ] **Dead relational display-roster adapters** — `IRoomRosterReader.GetDisplayPlayersPageAsync` + `PostgresRoomRosterReader` + `InMemoryRoomRosterReader` unused since Slice 2; `PostgresRoomDirectoryAndStageTests` relational caller needs rewiring before removal. surfaced by Inspector (2026-12-17) — reason: would lose coverage without re-anchoring.
- [ ] **Player-join relational fields feeding `DecideJoinPlayer`** — `Musically.API/Game/Shared/LifecycleOutcomes.cs:129-143`. surfaced by Inspector (2026-12-17) — reason: verify need under single-authority hydration.
- [ ] **Unused `CheckDisplayJoinAsync` / `RequiresDbLoad`** — `IRoomGrain.cs` / `GrainEdgeContracts.cs`. surfaced by Inspector (2026-12-17) — reason: dead API removal deferred.
- [ ] **`WakeRecoveredRoomAsync` silent no-op** — `Musically.API/Game/Grains/RoomGrain.cs:376-380`. surfaced by Inspector (2026-12-17) — reason: observability gap, non-blocking.

## Slice 3

- [ ] **Vue `hasSolvedCurrentRound` naming straggler** — `Musically.Web/src/components/player/PlayerSummaryPanel.vue:24`, `Musically.Web/src/components/player/PlayerPlayingPanel.vue:19,28`, `Musically.Web/src/views/PlayerView.vue:206,221`, `Musically.Web/src/composables/usePlayerGame.ts:78,386`, `Musically.Web/src/composables/usePlayerGuess.ts:16,65`, `Musically.Web/src/__tests__/replay.spec.ts:384,416` still derive/pass a client-only "title + artist solved in current song" flag as `hasSolvedCurrentRound`. surfaced by Inspector (2026-12-17T19:26:00Z) — reason: naming-only vocabulary cleanup beyond AC1 wire/DTO removal; no wire exposure and renaming would widen the surgical fix.
- [ ] **Golden v1 snapshot hydrate-path test coverage** — `Musically.Tests/Fixtures/replay_v1_golden.json` removed the legacy `lastRoundPoints` line; `Musically.Tests/Game/GoldenReplayV1Tests.cs:29,58` passes the event-envelope `schemaVersion` (1) into snapshot `Deserialize` on a v2-shaped fixture, while the new upcaster fact tests internal `UpgradeSnapshotPayload` directly. surfaced by Inspector (2026-12-17T19:26:00Z) — reason: production v1→v2 read path verified by source reasoning; add a hydrate-path test with real legacy JSON as non-blocking test hardening.
- [ ] **Hub `CreateGameRoom`/`ReplaceAndCreateGameRoom` default `totalRounds = 10`** — `Musically.API/Hubs/GameHub.cs:42,61` retains the 10-round default while frontend `DEFAULT_GAME_ROUNDS = 3`; all current callers pass explicit counts. surfaced by Inspector (2026-12-17T19:26:00Z) — reason: frozen 7-arg Hub contract/default change out of Slice 3 scope (AC only removed `maskUtils.ts` defaults).
- [ ] **AC4 audit script CI wiring + no-op path normalization** — `scripts/audit-legacy-names.mjs:40` uses a no-op `p.split('/').join('/')` normalization, and the script is not invoked from `.github/workflows/**` (only `scripts/smoke-test.mjs` is wired at `build.yml:162` / `post-deploy-smoke.yml:87`), so the AC4 gate runs manually. surfaced by Inspector (2026-12-17T19:46:00Z) — reason: AC4 required the audit result; CI wiring and code cleanup are non-blocking hardening beyond Slice 3 scope.

## Slice 4

- [x] **Stale `RoomStateProjections` reference in engineering standards** — `.docs/architecture/engineering-standards.md:27` still cites the removed `RoomStateProjections` helper as the projection-extraction example. surfaced by Inspector (2026-12-17T20:07:00Z) — reason: `.docs/**` is Architect/Archivist lane and out of Builder scope for Slice 4; **resolved** by Archivist during Slice 4 docs sync (updated to `RoomLeaderboardProjections`/`RoomSyncProjections` plus the group-boundary rule).
