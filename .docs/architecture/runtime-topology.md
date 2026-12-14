# Runtime Topology, Persistence & Failover

## System Architecture (2 Services + Postgres + Flyway)
- **Web (`Caddy 2` + `Vue 3` SPA):** Serves static SPA assets, configures `trusted_proxies static private_ranges`, and reverse-proxies `/api/*`, `/hubs/*` (WebSockets), and `/media/*` (uncompressed range streaming) to internal `.NET 11` API (`API_INTERNAL_URL`).
- **API (`.NET 11` + `SignalR` + `PostgreSignalR` + `Orleans`):** Private-only service behind Caddy running an in-process Orleans silo (`UseLocalhostClustering()`, single-replica `numReplicas = 1`). Connects to `PostgreSQL 17` via one shared `NpgsqlDataSource` (`MaxPoolSize = 50` default ceiling) reused by DI and `AddPostgresBackplane(ChannelRouting.Shared, Prefix = "musictrivia")` + `AddBackplaneTablePayloadStrategy`.
- **Flyway 13:** Applies `V1..VN` migrations before API traffic; local Compose also loads demo track seeds.

## Hot-Path Concurrency, Timers & Crash Recovery (`ADR 10`)
1. **Single-Threaded `RoomGrain` Virtual Actors:** Every active trivia room executes inside an isolated `IRoomGrain` (`RoomGrain`, keyed by `roomCode`) with FIFO single-threaded turn scheduling and zero `SemaphoreSlim` room locks.
2. **Event-Driven Per-Grain Timers & Idle Deactivation:**
   - Each active `RoomGrain` arms its `250 ms` reveal/expiry/auto-advance `IGrainTimer` strictly while `Playing` or in an auto-advancing summary phase (and disposes it immediately when paused, awaiting manual advance, idle, or finished).
   - Each active `RoomGrain` updates its `heartbeat_utc` via a per-grain `2 s` timer while `!IsLobby && !IsFinished` (`RequiresHeartbeatPersistence`), and calls `DeactivateOnIdle()` (alongside `GrainCollectionOptions.CollectionAge = 2m`) when finished with zero remaining connections.
   - Slow external HTTP calls (Spotify playlist resolution, track playback lookups) and directory/track DB queries execute in stateless coordinators *before* or *around* grain turns so I/O never stalls concurrent guesses or grain timers.
3. **Async Event Writer & Reactive Relational Projector (`Channel` Batching):**
   - `RoomEventPersistenceHostedService` (`Musically.API.Persistence.Projectors`, implementing `IRoomEventSink`) drains bounded batches (`25 ms` or `200` items, capacity `20,000`) into `V11` `room_events` (excluding `250 ms` `CharRevealedEvent` ticks), round-boundary `room_snapshots`, and `RoomEventRelationalProjector` (`rounds`, `rooms`, `room_players`, `round_results`, `round_plans`, `game_round_player_scores`, moderation/presence) with zero synchronous DB I/O on hot paths.
   - `FinishGameAsync` and game-completion paths `DrainAsync()` the sink before completing so relational leaderboards and replay logs are consistent immediately on game end.
4. **Single-Replica v1 (`numReplicas = 1`):** `PostgreSignalR` fans out server->client events only; it does not forward client->server Hub calls (`SubmitGuess`, `StartNextRound`). Keep `numReplicas = 1` until multi-replica Orleans clustering (`#77`) lands.
5. **Startup Crash Reconstruction:** On silo startup, `OrleansStartupRecoveryTask` runs `RoomRecoveryService.RecoverAbandonedRoomsAsync`, claiming stale rooms (`heartbeat_utc` expired or same-instance restart) via `owner_instance_id` (`RAILWAY_REPLICA_ID`) and activating their `RoomGrain` instances. `RoomGrain.OnActivateAsync` replays `#75` `room_snapshots` + tail `room_events` (with relational fallback for pre-`V11` rooms) and emits catch-up deltas.

## Core Tables (`V2`–`V11`)
`users`, `data_protection_keys`, `tracks`, `user_music_connections`, `rooms` (round plans/scoring mode/options/display hash), `rounds` (per-song rows with `reveal_seed` & timing offsets), `room_players`, `round_results` (`PK (round_id, player_session_id, solve_target)`), `room_kicked_players`, `room_score_adjustments`, `room_events` (`PK (room_code, seq)`), and `room_snapshots` (`PK (room_code)`).
