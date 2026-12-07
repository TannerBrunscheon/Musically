# Validation Baselines — Musically

> Inspector verifies code and tests against these authoritative project gates and golden invariants before closing any slice.

## Automated Build & Test Gates
- **Backend (with Postgres 17):**
  ```bash
  docker compose -f build/docker-compose.yaml up -d db flyway
  dotnet test Musically.sln --verbosity normal
  ```
  Requires `0` build warnings (`<TreatWarningsAsErrors>True</TreatWarningsAsErrors>`) and `100%` passing xUnit tests (`190` tests as of `#36` / `PR #45`).
- **Frontend (`Musically.Web`):**
  ```bash
  npm --prefix Musically.Web run lint:oxlint
  npm --prefix Musically.Web run build
  npm --prefix Musically.Web test -- --run
  ```
  Requires `0` oxlint warnings/errors, clean `vue-tsc --build` + `vite build`, and `41/41`+ passing Vitest tests.
- **Config / Hooks / IaC Integrity:**
  ```bash
  python3 -m json.tool .agents/hooks.json > /dev/null
  python3 -m py_compile .agents/scripts/pre-tool-guard.py .agents/scripts/gh_project.py
  npm run typecheck
  ```

## Runtime & Protocol Baselines
- **Hot-Path Payload Budget:** Per-tick (`RevealCharacters`) and per-guess SignalR broadcasts `< 1 KB`; capped Top-15 summaries (`RoundEnded`, `StageSummaryUpdated`, `RoomRosterUpdated`) `< 4 KB` (safely beneath PostgreSQL `NOTIFY` 8,000-byte ceiling).
- **Load & Latency Target (`Musically.LoadTest`):** `20` Hosts x `100` Players (`2,000` WebSockets), `< 100 ms` p95 guess evaluation, `< 5 s` crash recovery, `0` thread-pool starvation.
- **Single-Replica Gate (`v1`):** `numReplicas = 1` in [`.railway/railway.ts`](../../.railway/railway.ts) until an owner-forwarding RPC layer exists.
