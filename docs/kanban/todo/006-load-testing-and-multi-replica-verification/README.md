# Card 006 — Load Testing & Crash Recovery Verification (Milestone 4)

- **Status:** `todo`
- **Depends On:** `004`

## Goal

Prove the v1 single-replica (`numReplicas = 1`) architecture meets target scale (**20 concurrent active rooms × 50–100 players = 1,000–2,000 concurrent WebSockets**) with zero thread-pool starvation, sub-100ms guess latency, and `< 5 s` crash/restart recovery.

## Scope

1. **`Musically.LoadTest/` Console Harness:**
   * Spin up 20 simulated Host `HubConnection` clients and 2,000 Player `HubConnection` clients (pinned to WebSockets with `skipNegotiation: true`).
   * Trigger simultaneous round starts and burst `SubmitGuess` waves (e.g., 100 players/room guessing within 2 seconds).
2. **Metrics & Assertions:**
   * Measure p50 / p95 / p99 `SubmitGuess` round-trip latency (`target: p95 < 100 ms`).
   * Verify ThreadPool queue depth / zero starvation and verify PostgreSQL connection pool stays flat under burst solves.
   * Assert all `RevealCharacters` and guess payloads remain `< 1 KB`, and Top-15 `RoundEnded` / `RoomRosterUpdated` stay `< 4 KB`.
3. **Crash / Restart Recovery Test (plus v2 Scaling Gate Note):**
   * Kill and restart the API container mid-round and verify it reclaims active rooms (`heartbeat_utc > 5 s` or matching `owner_instance_id`), deterministically reconstructs `RoomRuntimeState` from Postgres `rounds`, and emits catch-up `RevealCharacters` within `~5 s`.
   * Before running against Railway `test`, temporarily disable `sleepApplication` on `test` so cold-start sleeping doesn't interfere with load metrics.
   * Document the **v2 horizontal scaling prerequisite** (owner-forwarding RPC / virtual actor routing for client Hub invocations) before ever setting `numReplicas > 1`.

## Acceptance Criteria

- [ ] 20 hosts + 2,000 concurrent WebSocket players complete multi-round load run cleanly on `numReplicas = 1`.
- [ ] p95 guess latency `< 100 ms` with zero dropped solves in `round_results` and consistent `room_players.total_score`.
- [ ] API crash/restart recovery verified `< 5–6 s` with deterministic reveal schedule continuation.
