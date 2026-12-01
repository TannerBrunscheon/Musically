# Card 002 — Core Solution, DB Schema & PostgreSignalR Backplane (Milestone 1)

- **Status:** `todo`
- **Depends On:** `001` (Architecture & open decisions reviewed)

## Goal

Wire up the real-time SignalR hub shell, `PostgreSignalR` PostgreSQL backplane (`ChannelRouting.Shared`), and Flyway core game schema so multi-replica SignalR messaging works end-to-end.

## Scope

1. **NuGet Packages (`Directory.Packages.props` + `Musically.API.csproj`):**
   * Add `PostgreSignalR` (`1.1.0+`), `Dapper`, and an Argon2id library (e.g., `Konscious.Security.Cryptography.Argon2` or `Isopoh.Cryptography.Argon2`) using central package versioning (cookie auth is built into .NET 10 ASP.NET Core).
2. **PostgreSignalR & Self-Hosted Cookie Auth (`Program.cs`):**
   * Register shared `NpgsqlDataSource` and `.AddSignalR().AddPostgresBackplane(dataSource, ...)` with `Prefix = "musictrivia"`, `ChannelRouting = ChannelRouting.Shared`, and `.AddBackplaneTablePayloadStrategy(AutomaticCleanup = true, AutomaticCleanupTtlMs = 5000, AutomaticCleanupIntervalMs = 60000)`.
   * Configure `.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(...)` (`HttpOnly`, `Secure`, `SameSite=Lax`, `401` JSON on `OnRedirectToLogin` for `/api/*`), `UseForwardedHeaders` (`XForwardedProto`, `XForwardedHost`), plus a Postgres-backed `IXmlRepository` (`data_protection_keys`) so multiple API replicas decrypt auth cookies consistently.
   * Implement bounded **Argon2id** password hashing service (`m=19456 KiB / 19 MiB, t=2, p=1`, PHC string format, `SemaphoreSlim(4, 4)` concurrency cap, `CryptographicOperations.FixedTimeEquals`, transparent rehash-on-login) + 12–128 char NIST policy and per-IP/email rate limiting on `/api/auth/{register,login}`.
   * Support optional `Auth__BootstrapAdminEmail` to auto-promote the matching account to `is_admin = true` on registration.
   * Map `GameHub` at `/hubs/game` (no class-level `[Authorize]` so guest players can connect; `[Authorize]` on `CreateRoom` and `/api/profile/*`).
3. **Strongly-Typed Contract & Auth/Profile Endpoints (`Musically.API/Hubs/`, `Endpoints/`):**
   * Implement `IGameClient`, `GameHub`, and DTO records defined in [docs/signalr-contract.md](../../../signalr-contract.md) (using public `PlayerId`, never broadcasting `playerSessionId`).
   * Implement `POST /api/auth/register`, `POST /api/auth/login`, `POST /api/auth/logout`, `GET /api/auth/me`, and `GET /api/profile/me`.
   * Implement `CreateRoom` (requires authenticated Host), `JoinRoomAsHost`, `JoinRoomAsPlayer` (guest or signed-in user), and SHA-256 `hostToken` hashing.
4. **Database Schema (`Musically.Database/migrations/V2__core_game_tables.sql`):**
   * Create `users`, `user_external_logins`, `user_passkeys`, `webauthn_challenges`, `data_protection_keys`, `tracks`, `rooms` (`host_user_id`), `rounds`, `room_players` (`public_player_id`, nullable `user_id`), and `round_results` (nullable `user_id` + composite `PRIMARY KEY (round_id, player_session_id)`).
   * Update `Musically.Database/seeds/R__local_seed.sql` with sample test tracks for local development.

## Acceptance Criteria

- [ ] `dotnet build Musically.sln` and `dotnet test Musically.sln` pass with 0 warnings (including xUnit tests for Argon2id PHC hashing/verification, parameter upgrade rehash, and 12–128 char policy).
- [ ] `docker compose -f build/docker-compose.yaml up --build` applies `V1` and `V2` cleanly via Flyway.
- [ ] Register/login/logout issue and clear `HttpOnly` cookies; `CreateRoom` rejects anonymous callers while `JoinRoomAsPlayer` allows guests.
- [ ] Two local API instances sharing Postgres decrypt each other's auth cookies (via `data_protection_keys`) and relay `IGameClient` group messages via `PostgreSignalR`.
- [ ] `Flyway`, `API`, and `Web` deploy cleanly in Railway `test`.
