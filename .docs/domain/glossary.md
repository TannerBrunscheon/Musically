# Extended Domain Glossary

See [root `CONTEXT.md`](../../CONTEXT.md) for primary domain terms. Supplementary technical & operational terminology:

- **PostgreSignalR Backplane**: SignalR scale-out adapter configured with `ChannelRouting.Shared`, prefix `musictrivia`, single shared `NpgsqlDataSource`, and `AddBackplaneTablePayloadStrategy` (`NOTIFY` 8 KB ceiling).
- **BFF Auth (`musically.auth`)**: Backend-for-Frontend authentication pattern where `.NET 11` holds OIDC secrets and sets an `HttpOnly; SameSite=Lax` cookie; Vue 3 holds zero tokens or auth SDKs.
- **Claim Guest Stats (`claim-guest`)**: Attaching unclaimed guest `room_players` and `round_results` rows (`user_id IS NULL`) to a newly signed-in user via secret `playerSessionId`.
- **Host Token (`hostToken`)**: High-entropy per-room bearer secret stored client-side in `sessionStorage` and hashed (SHA-256) in Postgres `rooms.host_token_hash`; recoverable for the owning `host_user_id`.
- **Round-Relative Elapsed Time**: `currentAudioPositionMs - startOffsetMs`, normalized across both HTML5 `<audio>` and Spotify Web Playback SDK.
- **Chunked Scoreboard Reveal (`ChunkedLeaderboardReveal.vue`)**: Stage Display summary presentation staging uncapped standings bottom-up at the configured `ScoreboardRevealIntervalMs` cadence (`0` / `1000` / `1500` / `2000 ms`); Stage reports completion via `NotifyStageRevealCompleted` before the server holds `SummaryDurationMs`.
- **Room Options (`RoomOptionsDto`)**: Unified extensible configuration bundle separating Lobby-locked game rules (`ScoringMode`), live mid-game pacing (`EndSongEarlyEnabled`, `ScoreboardRevealIntervalMs`, `AutoAdvanceEnabled`, `SummaryDurationMs`), and unstarted-round playlist/song-count settings. Embedded as a value object on `RoomRuntimeState`, `RoomCreatedEvent`, `RoomOptionsUpdatedEvent`, `RoomRuntimeSnapshot`, and `CreateGameRoom` requests with `DefaultSummaryDurationMs = 10000` clamped by `NormalizeOptions`.
- **Display Group (`room:{roomCode}:display`)**: Read-only SignalR group for Stage Display clients authenticated via `displayToken` (`rooms.display_token_hash`).
- **Room Blocklist (`room_kicked_players`)**: Persisted per-room eviction list keyed by `player_session_id` (and `user_id` when registered) blocking kicked players from rejoining across refreshes.
- **Deterministic Simulation Harness (`Musically.Tests/Simulation/`)**: Seeded PRNG + `FakeTimeProvider` test runner driving randomized multi-round streams of guesses, disconnects, drift spikes, queue edits, and crash recoveries against `Decide`/`Apply` to verify state-machine and replay invariants.
- **Schema Version (`SchemaVersion`)**: Monotonic `int` format number (`CurrentSchemaVersion = 1`) embedded on `RoomEventEnvelope` and `RoomRuntimeSnapshot` at persistence time, enabling forward-compatible upcasting without breaking existing persisted JSONB payloads.
- **Event-Sourced Projection**: Asynchronous persistence pattern where `room_events` and `room_snapshots` act as the authoritative recovery log while relational tables (`rooms`, `rounds`, `room_players`, `round_results`) remain updated for profile stats, guest claims, and smoke/parity queries.
