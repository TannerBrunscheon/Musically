# Runtime Topology, Persistence & Failover

## System Architecture (2 Services + Postgres + Flyway)
- **Web (`Caddy 2` + `Vue 3` SPA):** Serves static SPA assets, configures `trusted_proxies static private_ranges`, and reverse-proxies `/api/*`, `/hubs/*` (WebSockets), and `/media/*` (uncompressed range streaming) to internal `.NET 11` API (`API_INTERNAL_URL`).
- **API (`.NET 11` + `SignalR` + `PostgreSignalR`):** Private-only service behind Caddy. Connects to `PostgreSQL 17` via one shared `NpgsqlDataSource` (`MaxPoolSize = 50` default ceiling) reused by DI and `AddPostgresBackplane(ChannelRouting.Shared, Prefix = "musictrivia")` + `AddBackplaneTablePayloadStrategy`.
- **Flyway 13:** Applies `V1..VN` migrations before API traffic; local Compose also loads demo track seeds.

## Hot-Path Concurrency & Crash Recovery
1. **Per-Room `SemaphoreSlim(1, 1)`:** Mutable `RoomRuntimeState` mutations acquire the room lock in `try/finally`, compute state/deltas in memory, enqueue async work, and return immediately.
2. **250ms Tick Loop (`RoomTickHostedService`):** Drives progressive `RevealCharacters` deltas (`< 1 KB`), auto-advance summary countdowns, and pause detection (`> 6s` missing heartbeat or `3s` disconnect grace).
3. **Async Solve & Event Writers (`Channel` Batching):**
   - `RoundPersistenceHostedService` drains `RoundSolveEvent` batches (`500 ms` or `50` items) into `room_players` & `round_results`.
   - `RoomEventPersistenceHostedService` (`IRoomEventSink`) drains bounded batches (`150 ms` or `50` items, capacity `20,000`) into `V11` `room_events` (excluding `250 ms` `CharRevealedEvent` ticks) and round-boundary `room_snapshots` with zero synchronous DB I/O on hot paths.
4. **Single-Replica v1 (`numReplicas = 1`):** `PostgreSignalR` fans out server->client events only; it does not forward client->server Hub calls (`SubmitGuess`, `StartNextRound`). Keep `numReplicas = 1` until a v2 owner-forwarding RPC layer exists.
5. **Startup Crash Reconstruction:** Stale rooms (`heartbeat_utc` expired) are claimed via `owner_instance_id` (`RAILWAY_REPLICA_ID`). `RoomRecoveryService` replays `room_snapshots` + tail `room_events` (deriving reveals from `RevealSeed` and emitting catch-up deltas) when `V11` event rows exist, falling back to relational recovery for legacy pre-`V11` rooms.

## Core Tables (`V2`–`V11`)
`users`, `data_protection_keys`, `tracks`, `user_music_connections`, `rooms` (round plans/scoring mode/options/display hash), `rounds` (per-song rows with `reveal_seed` & timing offsets), `room_players`, `round_results` (`PK (round_id, player_session_id, solve_target)`), `room_kicked_players`, `room_score_adjustments`, `room_events` (`PK (room_code, seq)`), and `room_snapshots` (`PK (room_code)`).
