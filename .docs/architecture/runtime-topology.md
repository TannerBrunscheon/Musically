# Runtime Topology, Persistence & Failover

## System Architecture (2 Services + Postgres + Flyway)
- **Web (`Caddy 2` + `Vue 3` SPA):** Serves static SPA assets, configures `trusted_proxies static private_ranges`, and reverse-proxies `/api/*`, `/hubs/*` (WebSockets), and `/media/*` (uncompressed range streaming) to internal `.NET 11` API (`API_INTERNAL_URL`).
- **API (`.NET 11` + `SignalR` + `PostgreSignalR`):** Private-only service behind Caddy. Connects to `PostgreSQL 17` via one shared `NpgsqlDataSource` (`MaxPoolSize = 50` default ceiling) reused by DI and `AddPostgresBackplane(ChannelRouting.Shared, Prefix = "musictrivia")` + `AddBackplaneTablePayloadStrategy`.
- **Flyway 13:** Applies `V1..VN` migrations before API traffic; local Compose also loads demo track seeds.

## Hot-Path Concurrency & Crash Recovery
1. **Per-Room `SemaphoreSlim(1, 1)`:** Mutable `RoomRuntimeState` mutations acquire the room lock in `try/finally`, compute state/deltas in memory, enqueue async work, and return immediately.
2. **250ms Tick Loop (`RoomTickHostedService`):** Drives progressive `RevealCharacters` deltas (`< 1 KB`), auto-advance summary countdowns, and pause detection (`> 6s` missing heartbeat or `3s` disconnect grace).
3. **Async Solve Writer (`Channel<RoundSolveEvent>`):** `RoundPersistenceHostedService` drains batches (`500 ms` or `50` items) in a single Postgres transaction: ensures `room_players`, inserts `round_results` (`ON CONFLICT (round_id, player_session_id) DO NOTHING`), and updates authoritative `total_score`.
4. **Single-Replica v1 (`numReplicas = 1`):** `PostgreSignalR` fans out server->client events only; it does not forward client->server Hub calls (`SubmitGuess`, `StartNextRound`). Keep `numReplicas = 1` until a v2 owner-forwarding RPC layer exists.
5. **Startup Crash Reconstruction:** Stale rooms (`heartbeat_utc` expired) are claimed via `owner_instance_id` (`RAILWAY_REPLICA_ID`) + `rounds` (`reveal_seed`, `paused_duration_ms`, `drift_adjustment_ms`), rebuilding `RevealSchedule` and emitting catch-up deltas.

## Core Tables (`V2`–`V6`)
`users`, `data_protection_keys`, `tracks`, `user_music_connections`, `rooms` (with round plans/scoring mode/counts), `rounds` (per-song rows with `reveal_seed` & timing offsets), `room_players` (secret `player_session_id` + public `public_player_id`), and `round_results` (`PK (round_id, player_session_id)`).
