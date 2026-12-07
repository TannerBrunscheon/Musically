# Validation Baselines — Musically

> Inspector verifies code and tests against these authoritative project gates and golden invariants before closing any slice.

## Automated Build & Test Gates
- **Backend (with Postgres 17):**
  ```bash
  docker compose -f build/docker-compose.yaml up -d db flyway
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
- **Config / Hooks / IaC Integrity:**
  ```bash
  python3 -m json.tool .agents/hooks.json > /dev/null
  python3 -m py_compile .agents/scripts/pre-tool-guard.py .agents/scripts/gh_project.py
  npm run typecheck
  ```

## Runtime, Load & Degradation Baselines
- **Hot-Path Payload Budget:** Per-tick (`RevealCharacters`) and per-guess SignalR broadcasts `< 1 KB`; capped Top-15 summaries (`RoundEnded`, `StageSummaryUpdated`, `RoomRosterUpdated`) `< 4 KB` (safely beneath PostgreSQL `NOTIFY` 8,000-byte ceiling).
- **Load & Latency Target (`Musically.LoadTest`):** `20` Hosts x `50–100` Players (`1,000–2,000` WebSockets), `< 100 ms` p95 guess evaluation, `< 2,000 ms` connect p95, `< 6 s` API crash recovery, `0%` errors, and `100%` solve/DB parity.
- **End-of-Pipeline Degradation Check:** Run `Musically.LoadTest` (`--mode full-game --crash-container musically_api_local --enable-sla-gate true`) against the rebuilt Docker Compose stack periodically / at the close of full-pipeline features touching `Musically.API/Game/**`, `Hubs/**`, `RoomStateStore`, or `migrations/**`, comparing p95 latency, payload sizes, DB connections, and error rate against baseline:
  - **`#38` verified (`20x50` = `1,020` WS, 2 rounds, 60% wrong wave, 10% reconnects, crash recovery):** `0.00%` errors, `SubmitGuess:RoundTrip` `0.9 ms` p95 (`26.0 ms` max), `PlayerConnect` `155.4 ms` p95, `RevealCharacters` `166 B` max, `RoundEnded/Roster` `2,253 B` max, DB parity `4000/4000`, crash recovery `1,009 ms`.
  - **`#37` / PR `#50` verified (`20x50` = `1,020` WS, 2 rounds, 60% wrong wave, 10% reconnects, crash recovery):** `0.00%` errors, `SubmitGuess:RoundTrip` `0.9 ms` p95 (`18.7 ms` max), `PlayerConnect` `68.9 ms` p95, `RevealCharacters` `167 B` max, `RoundEnded/Roster` `2,261 B` max, DB parity `4000/4000`, crash recovery `1,036 ms`.
- **Single-Replica Gate (`v1`):** `numReplicas = 1` in [`.railway/railway.ts`](../../.railway/railway.ts) until an owner-forwarding RPC layer exists.
