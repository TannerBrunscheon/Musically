# Card 002 — Core Solution, DB Schema & PostgreSignalR Backplane (Milestone 1)

- **Status:** `in-progress`
- **Depends On:** `001` (Architecture & open decisions reviewed)

## Goal

Wire up the real-time SignalR hub shell, `PostgreSignalR` PostgreSQL backplane (`ChannelRouting.Shared`), self-hosted Logto OIDC BFF (`HttpOnly` cookie + `data_protection_keys`), and Flyway core game schema (`V2__core_game_tables.sql`).

## Scope

1. **NuGet Packages (`Directory.Packages.props` + `Musically.API.csproj`):**
   * Add `PostgreSignalR` (`1.1.0+`), `Dapper`, and `Microsoft.AspNetCore.Authentication.OpenIdConnect` (`10.0.15`) using central package versioning.
2. **PostgreSignalR, Fail-Fast Health & Logto OIDC BFF (`Program.cs`):**
   * Register a **single** `NpgsqlDataSource` shared by DI and `.AddSignalR().AddPostgresBackplane(dataSource, ...)` (`Prefix = "musictrivia"`, `ChannelRouting = ChannelRouting.Shared`) + `.AddBackplaneTablePayloadStrategy(AutomaticCleanup = true, AutomaticCleanupTtlMs = 5000, AutomaticCleanupIntervalMs = 60000)`.
   * Fail fast at startup (or return `503` on `/health`) if `DBConnectionString` is missing outside `Development`.
   * Configure `.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(...)` (`musically.auth`, `HttpOnly`, `SameSite=Lax`, `CookieSecurePolicy.Always` outside `Development` and `SameAsRequest` in `Development`, `401` JSON on `OnRedirectToLogin` for `/api/*`) paired with `.AddOpenIdConnect(...)` pointing at the live standalone **Logto** SSO (`TannerBrunscheon/Identity` — `https://logto-auth-production-1067af9e.up.railway.app/oidc` or `https://auth.<yourdomain>/oidc`: `Logto:Authority`, `Logto:ClientId`, `Logto:ClientSecret`, `ResponseType = "code"`, `UsePkce = true`, `GetClaimsFromUserInfoEndpoint = true`, `CallbackPath = "/api/auth/callback"`, `SignedOutCallbackPath = "/api/auth/signout-callback"`).
   * Register `Musically Web BFF` as a **Traditional Web** app in Logto Admin Console (`https://logto-admin-production-5ad6b2ca.up.railway.app`) for Railway `test` (and local dev), then declare `Logto__*` + `Auth__BootstrapAdminEmail` with `preserve()` in `.railway/railway.ts`.
   * Configure `UseForwardedHeaders` (`XForwardedProto`, `XForwardedHost`, `ForwardLimit = 2`, cleared `KnownIPNetworks`/`KnownProxies`) and Postgres-backed `IXmlRepository` (`data_protection_keys`) so auth and OIDC correlation cookies survive restarts.
   * Add explicit `/hubs/*` WebSocket `Origin` validation middleware (CSWSH guard), keep CORS closed when `Cors:AllowedOrigins` is empty, validate `Origin`/`X-Requested-With` on mutating `/api/*`, and validate `returnUrl` on `GET /api/auth/login` as strictly local (`StartsWith('/') && !StartsWith("//")`).
   * In `OnTokenValidated`, upsert `users` (`logto_subject`, `email`, `display_name`, `avatar_url`) from Logto `/oidc/me` userinfo, attach `user_id` + `is_admin` claims, and auto-promote `Auth__BootstrapAdminEmail` **only** when `email_verified = true` **and** `NOT EXISTS (SELECT 1 FROM users WHERE is_admin = true)`.
   * Map `GameHub` at `/hubs/game` (no class-level `[Authorize]` so guest players can connect; `[Authorize]` on **all** Host Hub methods and `/api/profile/*`).
3. **Strongly-Typed Contract & Auth/Profile Endpoints (`Musically.API/Hubs/`, `Endpoints/`):**
   * Implement `IGameClient`, `GameHub`, and DTO records defined in [docs/signalr-contract.md](../../../signalr-contract.md) (using public `PlayerId`, never broadcasting `playerSessionId`).
   * Implement `GET /api/auth/login`, `POST /api/auth/logout`, `GET /api/auth/me`, and `GET /api/profile/me`.
   * Implement `CreateRoom(hostName, totalRounds)`, `JoinRoomAsHost`, `RecoverHostToken`, `JoinRoomAsPlayer` (CSPRNG UUIDv4 `playerSessionId`, synchronous `room_players` upsert), and SHA-256 `hostToken` hashing.
4. **Database Schema (`Musically.Database/migrations/V2__core_game_tables.sql`):**
   * Create `users` (`logto_subject UNIQUE NOT NULL`, `CHECK (email IS NULL OR email = lower(email))`), `user_music_connections` (`encrypted_refresh_token`), `data_protection_keys`, `tracks` (`provider_type`, `external_track_id`, `album_art_url`, `start_offset_ms`, nullable `audio_url`), `rooms` (`host_user_id`), `rounds` (including `paused_at_utc`, `paused_duration_ms`, `drift_adjustment_ms`, `last_known_audio_offset_ms`), `room_players` (`public_player_id`, nullable `user_id`), and `round_results` (`round_number`, nullable `user_id`, composite `PRIMARY KEY (round_id, player_session_id)`), plus all 7 indexes from [docs/architecture.md](../../../architecture.md).
   * Update `Musically.Database/seeds/R__local_seed.sql` with sample test tracks for local development.

## Acceptance Criteria

- [x] `dotnet build Musically.sln` and `dotnet test Musically.sln` pass with 0 warnings (including xUnit tests for local-only `returnUrl` Open-Redirect guard, CSWSH `Origin` rejection, and verified-email zero-admins bootstrap guard).
- [x] `docker compose -f build/docker-compose.yaml up --build` applies `V1` and `V2` cleanly via Flyway.
- [ ] Logto OIDC BFF `/api/auth/login` -> Logto -> `/api/auth/callback` sets the `HttpOnly` cookie; Host Hub methods reject anonymous callers while `JoinRoomAsPlayer` allows guests *(Hub guest/host authorization verified in `ApiIntegrationTests`; live Logto callback pending Railway `test` DNS + Logto app setup)*.
- [x] Cookie decryption works cleanly across API container restarts via `data_protection_keys`, and `PostgreSignalR` uses a single shared `NpgsqlDataSource`.
- [ ] `Flyway`, `API`, and `Web` deploy cleanly in Railway `test`.
