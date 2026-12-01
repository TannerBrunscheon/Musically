# Card 006 — Load Testing & Multi-Replica Verification (Milestone 4)

- **Status:** `todo`
- **Depends On:** `004`

## Goal

Prove the architecture meets target scale (**20 concurrent active rooms × 50–100 players = 1,000–2,000 concurrent WebSockets**) with zero thread-pool starvation and sub-100ms guess latency.

## Scope

1. **`Musically.LoadTest/` Console Harness:**
   * Spin up 20 simulated Host `HubConnection` clients and 2,000 Player `HubConnection` clients (pinned to WebSockets with `skipNegotiation: true`).
   * Trigger simultaneous round starts and burst `SubmitGuess` waves (e.g., 100 players/room guessing within 2 seconds).
2. **Metrics & Assertions:**
   * Measure p50 / p95 / p99 `SubmitGuess` round-trip latency (`target: p95 < 100 ms`).
   * Verify ThreadPool queue depth / zero starvation and verify PostgreSQL connection pool stays flat under burst solves.
   * Assert all `RevealCharacters` and group payloads remain `< 1 KB`.
3. **Multi-Replica Failover Test:**
   * Run 2 API replicas behind Caddy/load balancer, kill the replica owning active rooms mid-round, and verify the surviving replica claims rooms within `~5 s` and resumes reveals accurately.

## Acceptance Criteria

- [ ] 20 hosts + 2,000 concurrent WebSocket players complete multi-round load run cleanly.
- [ ] p95 guess latency `< 100 ms` with zero dropped solves in `round_results`.
- [ ] Replica crash failover verified `< 5–6 s` with deterministic reveal schedule continuation.
