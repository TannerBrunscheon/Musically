# Card 002 — Core Solution, DB Schema & PostgreSignalR Backplane (Milestone 1)

- **Status:** `todo`
- **Depends On:** `001` (Architecture & open decisions reviewed)

## Goal

Wire up the real-time SignalR hub shell, `PostgreSignalR` PostgreSQL backplane (`ChannelRouting.Shared`), self-hosted Cookie Auth + Argon2id + Data Protection keys, and Flyway core game schema (`V2__core_game_tables.sql`).

## Scope

1. **NuGet Packages (`Directory.Packages.props` + `Musically.API.csproj`):**
   * Add `PostgreSignalR` (`1.1.0+`), `Dapper`, and `Isopoh.Cryptography.Argon2` (using central package versioning; cookie auth is built into .NET 10 ASP.NET Core).
2. **PostgreSignalR, Fail-Fast Health & Self-Hosted Cookie Auth (`Program.cs`):**
   * Register a **single** `NpgsqlDataSource` shared by DI and `.AddSignalR().AddPostgresBackplane(dataSource, ...)` (`Prefix = "musictrivia"`, `ChannelRouting = ChannelRouting.Shared`) + `.AddBackplaneTablePayloadStrategy(AutomaticCleanup = true, AutomaticCleanupTtlMs = 5000, AutomaticCleanupIntervalMs = 60000)`.
   * Fail fast at startup (or return `503` on `/health`) if `DBConnectionString` is missing outside `Development`.
   * Configure `.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(...)` (`HttpOnly`, `SameSite=Lax`, `CookieSecurePolicy.Always` outside `Development` and `SameAsRequest` in `Development`, `401` JSON on `OnRedirectToLogin` for `/api/*`), `UseForwardedHeaders` (`XForwardedProto`, `XForwardedHost`, `ForwardLimit = 2`, cleared `KnownIPNetworks`/`KnownProxies`), and Postgres-backed `IXmlRepository` (`data_protection_keys`).
   * Add explicit `/hubs/*` WebSocket `Origin` validation middleware (CSWSH guard) and keep CORS closed when `Cors:AllowedOrigins` is empty.
   * Implement bounded **Argon2id** hashing service (`Isopoh.Cryptography.Argon2`, `m=19456 KiB / 19 MiB, t=2, p=1`, PHC string format, `Task.Run` inside `SemaphoreSlim(4, 4)` with bounded `WaitAsync` returning `503 Retry-After`, `CryptographicOperations.FixedTimeEquals`, dummy Argon2id verify on unknown email / null hash, transparent rehash-on-login), rate limiting *before* the semaphore, and `12–128` char NIST policy.
   * Secure admin bootstrap: require **both** `Auth__BootstrapAdminEmail` and secret `Auth__BootstrapAdminToken` AND `NOT EXISTS (SELECT 1 FROM users WHERE is_admin = true)` (or verified-email OAuth / manual SQL).
   * Map `GameHub` at `/hubs/game` (no class-level `[Authorize]` so guest players can connect; `[Authorize]` on **all** Host Hub methods and `/api/profile/*`).
3. **Strongly-Typed Contract & Auth/Profile Endpoints (`Musically.API/Hubs/`, `Endpoints/`):**
   * Implement `IGameClient`, `GameHub`, and DTO records defined in [docs/signalr-contract.md](../../../signalr-contract.md) (using public `PlayerId`, never broadcasting `playerSessionId`).
   * Implement `POST /api/auth/register`, `POST /api/auth/login`, `POST /api/auth/logout`, `GET /api/auth/me`, and `GET /api/profile/me`.
   * Implement `CreateRoom(hostName, totalRounds)`, `JoinRoomAsHost`, `RecoverHostToken`, `JoinRoomAsPlayer` (CSPRNG UUIDv4 `playerSessionId`, synchronous `room_players` upsert), and SHA-256 `hostToken` hashing.
4. **Database Schema (`Musically.Database/migrations/V2__core_game_tables.sql`):**
   * Create `users` (`CHECK (email = lower(email))`), `user_external_logins`, `user_passkeys`, `webauthn_challenges`, `data_protection_keys`, `tracks`, `rooms` (`host_user_id`), `rounds` (including `paused_at_utc`, `paused_duration_ms`, `drift_adjustment_ms`, `last_known_audio_offset_ms`), `room_players` (`public_player_id`, nullable `user_id`), and `round_results` (`round_number`, nullable `user_id`, composite `PRIMARY KEY (round_id, player_session_id)`), plus all indexes from [docs/architecture.md](../../../architecture.md).
   * Update `Musically.Database/seeds/R__local_seed.sql` with sample test tracks for local development.

## Acceptance Criteria

- [ ] `dotnet build Musically.sln` and `dotnet test Musically.sln` pass with 0 warnings (including xUnit tests for Argon2id PHC hashing/verification, dummy-verify timing path, rehash upgrade, `12–128` char policy, CSWSH `Origin` rejection, and bootstrap admin token guard).
- [ ] `docker compose -f build/docker-compose.yaml up --build` applies `V1` and `V2` cleanly via Flyway.
- [ ] Register/login/logout issue and clear `HttpOnly` cookies; Host Hub methods reject anonymous callers while `JoinRoomAsPlayer` allows guests.
- [ ] Cookie decryption works cleanly across API container restarts via `data_protection_keys`, and `PostgreSignalR` uses a single shared `NpgsqlDataSource`.
- [ ] `Flyway`, `API`, and `Web` deploy cleanly in Railway `test`.
