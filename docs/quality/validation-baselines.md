# Validation Baselines — Musically

> Inspector verifies code and tests against these authoritative project gates and golden invariants before closing any slice.

## Automated Build & Test Gates
- **Backend (with Postgres 19):**
  ```bash
  docker compose -f infra/docker/docker-compose.yaml up -d db flyway
  dotnet test Musically.sln --verbosity normal
  ```
  Requires `0` build warnings (`<TreatWarningsAsErrors>True</TreatWarningsAsErrors>`) and `100%` passing xUnit tests (`206` tests as of `#38`).
- **Frontend (`Musically.Web`):**
  ```bash
  npm --prefix Musically.Web run lint:oxlint
  npm --prefix Musically.Web run build
  npm --prefix Musically.Web test -- --run
  ```
  Requires `0` oxlint warnings/errors, clean `vue-tsc --build` + `vite build`, and `53/53`+ passing Vitest tests.
- **Legacy-Naming Audit (on-demand):** `node scripts/audit-legacy-names.mjs` is a manual pre-release check (not CI-wired per Brain decision).
- **Config / Hooks / IaC Integrity:**
  ```bash
  python3 -m json.tool .agents/hooks.json > /dev/null
  python3 -m py_compile .agents/scripts/pre-tool-guard.py .agents/scripts/gh_project.py
  npm run typecheck
  ```

## Characterization Oracle Baselines (`#70` Slice 1)
Frozen black-box regression oracle written **before** the oversized-file refactor (ADR 8, zero behavior change). Everything here must keep passing byte-for-byte through Slices 2–6; a change to any expected value is a production behavior change, not a test fix.
- **Pre-refactor baseline (unchanged):** `206` xUnit (`#38`) / `53` Vitest.
- **Post-Slice-1 oracle:** `218` xUnit (`206` + `12` new characterization tests, all passing, `0` failed, `0` skipped) with and without `MUSICALLY_TEST_DB`; `53` Vitest. Live check: `dotnet test Musically.sln --filter "FullyQualifiedName~Characterization"` → `12` passed.
- **Frozen files (no edits until Slice 7 cleanup):** `Musically.Tests/Characterization/**` and `Musically.Tests/ApiIntegrationTests.cs`. The suite imports only public surfaces — `Musically.API.Contracts`, `Musically.API.Hubs.GameHub`, `Musically.API.Auth` claim types, public HTTP/WebSocket routes, and raw SQL — and holds **zero** references to `RoomEngineService`, `IRoomStateStore`, `IRoomDirectoryService`, `RoomRuntimeState`, or `Musically.API.Game.*`, so it survives internal class deletions and store splits.
- **Frozen wire contract:** `36` `GameHub` public hub methods (with per-method `[Authorize]` flag), `20` `IGameClient` callbacks, and all `27` public types in `Musically.API.Contracts` (`21` DTOs/records + `4` enums + `RevealTargetWire` + `IGameClient`) are pinned by reflection + `JsonSerializerDefaults.Web` JSON snapshots. `Musically.API.Contracts` stays the root CLR namespace when DTO files are split into subfolders in Slice 5.

## Runtime, Load & Degradation Baselines
- **Hot-Path Payload Budget:** Per-tick (`RevealCharacters`) and per-guess SignalR broadcasts `< 1 KB`; capped Top-15 summaries (`StageSummaryUpdated`, `RoomRosterUpdated`) `< 4 KB` (safely beneath PostgreSQL `NOTIFY` 8,000-byte ceiling).
- **Load & Latency Target (`Musically.LoadTest`):** `20` Hosts x `50–100` Players (`1,000–2,000` WebSockets), `< 100 ms` p95 guess evaluation, `< 2,000 ms` connect p95, `< 6 s` API crash recovery, `0%` errors, and `100%` solve/DB parity.
- **End-of-Pipeline Degradation Check:** Run `Musically.LoadTest` (`--mode full-game --crash-container musically_api_local --enable-sla-gate true`) against the rebuilt Docker Compose stack periodically / at the close of full-pipeline features touching `Musically.API/Game/**`, `Hubs/**`, `Persistence/**`, or `migrations/**`, comparing p95 latency, payload sizes, DB connections, and error rate against baseline:
  - **`#70` Slice 7 verified (`20x50` = `1,020` WS, 2 rounds, 60% wrong wave, 10% reconnects, crash recovery):** `0.00%` errors, `SubmitGuess:RoundTrip` `1.0 ms` p95 (`88.4 ms` max), `PlayerConnect` `108.7 ms` p95, `RevealCharacters` `166 B` max, `StageSummaryAndRoster` `2,254 B` max, DB parity `4000/4000`, crash recovery `985 ms`.
  - **`#38` verified (`20x50` = `1,020` WS, 2 rounds, 60% wrong wave, 10% reconnects, crash recovery):** `0.00%` errors, `SubmitGuess:RoundTrip` `0.9 ms` p95 (`26.0 ms` max), `PlayerConnect` `155.4 ms` p95, `RevealCharacters` `166 B` max, `StageSummaryAndRoster` `2,253 B` max, DB parity `4000/4000`, crash recovery `1,009 ms`.
  - **`#37` / PR `#50` verified (`20x50` = `1,020` WS, 2 rounds, 60% wrong wave, 10% reconnects, crash recovery):** `0.00%` errors, `SubmitGuess:RoundTrip` `0.9 ms` p95 (`18.7 ms` max), `PlayerConnect` `68.9 ms` p95, `RevealCharacters` `167 B` max, `StageSummaryAndRoster` `2,261 B` max, DB parity `4000/4000`, crash recovery `1,036 ms`.
- **Single-Replica Gate (`v1`):** `numReplicas = 1` in [`.railway/railway.ts`](../../.railway/railway.ts) until an owner-forwarding RPC layer exists.
