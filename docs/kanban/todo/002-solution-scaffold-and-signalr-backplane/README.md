# Card 002 — Core Solution, DB Schema & PostgreSignalR Backplane (Milestone 1)

- **Status:** `todo`
- **Depends On:** `001` (Architecture & open decisions reviewed)

## Goal

Wire up the real-time SignalR hub shell, `PostgreSignalR` PostgreSQL backplane (`ChannelRouting.Shared`), and Flyway core game schema so multi-replica SignalR messaging works end-to-end.

## Scope

1. **NuGet Packages (`Directory.Packages.props` + `Musically.API.csproj`):**
   * Add `PostgreSignalR` (`1.1.0+`) and `Dapper` (using central package versioning).
2. **PostgreSignalR Configuration (`Program.cs`):**
   * Register shared `NpgsqlDataSource` and `.AddSignalR().AddPostgresBackplane(dataSource, ...)` with `Prefix = "musictrivia"`, `ChannelRouting = ChannelRouting.Shared`, and `.AddBackplaneTablePayloadStrategy(AutomaticCleanup = true, AutomaticCleanupTtlMs = 5000, AutomaticCleanupIntervalMs = 60000)`.
   * Map `GameHub` at `/hubs/game`.
3. **Strongly-Typed Contract (`Musically.API/Hubs/`):**
   * Implement `IGameClient`, `GameHub`, and DTO records defined in [docs/signalr-contract.md](../../../signalr-contract.md).
   * Implement `CreateRoom`, `JoinRoomAsHost`, `JoinRoomAsPlayer` group wiring (`room:{roomCode}:host`, `room:{roomCode}:players`) and SHA-256 `hostToken` hashing.
4. **Database Schema (`Musically.Database/migrations/V2__core_game_tables.sql`):**
   * Create `tracks`, `rooms`, `rounds`, `room_players`, and `round_results` (with composite `PRIMARY KEY (round_id, player_session_id)` per architecture review).
   * Update `Musically.Database/seeds/R__local_seed.sql` with sample test tracks for local development.

## Acceptance Criteria

- [ ] `dotnet build Musically.sln` and `dotnet test Musically.sln` pass with 0 warnings.
- [ ] `docker compose -f build/docker-compose.yaml up --build` applies `V1` and `V2` cleanly via Flyway.
- [ ] Two local API instances pointing to the same Postgres instance relay `IGameClient` group messages across replicas via `PostgreSignalR`.
- [ ] `Flyway`, `API`, and `Web` deploy cleanly in Railway `test`.
