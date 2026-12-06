# Card 006 — Load Testing & Crash Recovery Verification (Milestone 4)

- **Status:** `in-progress`
- **Depends On:** `004`

## Goal

Prove the v1 single-replica (`numReplicas = 1`) architecture meets target scale (**20 concurrent active rooms × 50–100 players = 1,000–2,000 concurrent WebSockets**) with zero thread-pool starvation, sub-100ms guess latency, and `< 5 s` crash/restart recovery.

## Scope & Implementation

1. **`Musically.LoadTest/` Console Harness:**
   * Spins up `20` simulated Host `HubConnection` clients + `1,000–2,000` Player `HubConnection` clients pinned to WebSockets (`skipNegotiation: true`, matching `Origin` header).
   * Mints real ASP.NET Core `musically.auth` DataProtection cookies from `data_protection_keys` when `--db-connection` is supplied (zero API auth bypasses), or accepts `--host-cookie` / `--room-codes` / `--mode public-burst` against remote deployments (`https://musically-test.northforty.dev`).
   * Executes simultaneous HTTP + `/media` Range 206 bursts, Wrong-Guess cooldown storms, simultaneous `Artist` + `Title` guess burst waves (`--burst-window-ms` including `0 ms` instant barrier waves), and mid-round Reconnect storms.
   * Records `min / p50 / p75 / p90 / p95 / p99 / max / RPS / timeouts / latency buckets / error breakdowns` and SignalR payload sizes (`RevealCharacters < 1 KB`, `RoundEnded/Roster < 4 KB`), exporting JSON + Markdown reports.
2. **Hardening Fixes Discovered During Load Testing:**
   * **PostgreSQL Connection Pool Cap (`Program.cs`):** Default `MaxPoolSize` capped at `50` when omitted from `DBConnectionString` so `1,000–2,000` concurrent `JoinRoomAsPlayer` bursts keep Postgres connections flat (`51 / 51 / 51`) instead of exhausting `max_connections = 100`.
   * **Immediate Startup Crash Recovery (`RoomStateStore.cs` & `RoomEngineService.cs`):** Claim rooms owned by `@OwnerInstanceId` immediately on startup (`includeOwnedOnStartup: true`) and hydrate existing `CurrentRound == null` shells if clients reconnect faster than the first heartbeat sweep.
3. **Manual GitHub Actions Workflows & Local PC Runner:**
   * [.github/workflows/loadtest-runner-stack.yml](../../../../.github/workflows/loadtest-runner-stack.yml) (`workflow_dispatch` Compose `standard-1000ws`, `max-scale-2000ws`, `ramp-sweep`, `custom` + API `SIGKILL` crash recovery).
   * [.github/workflows/loadtest-remote.yml](../../../../.github/workflows/loadtest-remote.yml) (`workflow_dispatch` targeting `https://musically-test.northforty.dev` or custom URL).
   * `scripts/run-loadtest.sh` wrapper for running locally on PC against either local Docker Compose or `https://musically-test.northforty.dev`.

## Measured Benchmark Results (Linux Host + Docker Compose & Railway `test`)

- **Local Compose Scalability Ramp (`5x20 -> 10x50 -> 20x50 -> 20x100 = 2,020 WS`, `burst-window-ms = 1500`):**
  - `7,200` `SubmitGuess:RoundTrip`: **0 failures, 0 timeouts**, `p50 = 0.5 ms`, `p95 = 0.7 ms`, `Max = 64.7 ms` (`99.5% < 10 ms`)
  - `20x100` (`2,020` concurrent connections): `Connect p95 = 33.1 ms`, `Join p95 = 334.6 ms`, `Guess RT p95 = 0.7 ms`, Postgres pool flat `51 / 51 / 51`, DB parity `4000 / 4000` (`True`).
- **Local Compose Instantaneous Storm + Crash Recovery (`20x50 = 1,020 WS`, `burst-window-ms = 0`, mid-round API `SIGKILL`):**
  - `4,000` simultaneous zero-spread solves + `1,000` wrong guesses + `1,100` reconnects: **0 failures, 0 timeouts**, `SubmitGuess:WrongWave` `p95 = 20.9 ms`, `SubmitGuess:RoundTrip` `p50 = 21.0 ms`, `p95 = 113.7 ms`, `Max = 120.2 ms`, `RevealCharacters` max `166 B`, `RoundEnded` max `2,330 B`, API `SIGKILL` recovery in **`748 ms`**, DB parity `4000 / 4000` (`True`).
- **Remote `https://musically-test.northforty.dev` Burst (`PublicBurst`, `400` concurrent WS + `750` HTTP/Media requests, `burst-window-ms = 0`):**
  - **0 failures, 0 timeouts** across all `400` WebSockets, `800` Hub bursts, and `750` HTTP/`/media` Range 206 streams (cold wake `502.2 ms`, warm `/api/health` `55.8 ms`, `PublicWsConnect` `p50 = 364.5 ms` / `p95 = 617.2 ms`).

## Acceptance Criteria

- [x] 20 hosts + 2,000 concurrent WebSocket players complete multi-round load run cleanly on `numReplicas = 1`.
- [x] p95 guess latency `< 100 ms` under realistic burst (`0.7 ms` at `20x100`) with zero dropped solves in `round_results` and consistent `room_players.total_score`.
- [x] API crash/restart recovery verified `< 5–6 s` (`748 ms` measured) with deterministic reveal schedule continuation.
