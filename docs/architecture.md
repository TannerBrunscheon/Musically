# Proposed Technical Architecture

> **Status:** Proposed for Review (`Card 001`)  
> **Companion Docs:** [Requirements](requirements.md) · [SignalR Contract](signalr-contract.md) · [Implementation Plan](implementation-plan.md)

---

## 1. System Topology (Railway & Docker)

Musically follows the same clean 2-service + database deployment pattern used in `TeeTimeTally`, adapted for stateful in-memory game loops and WebSocket fan-out:

```mermaid
flowchart TD
    Host["Host Browser (Vue 3 + Cookie Session + HTML5 Audio)"] -->|"Same-Origin HTTPS + WSS (HttpOnly Cookie)"| Caddy["Web Service (Caddy 2 + Vue 3 Static SPA)"]
    Players["50-100 Player Browsers per Room (Guest or Signed-In Profile)"] -->|"Same-Origin HTTPS + WSS (HttpOnly Cookie)"| Caddy
    Host -.->|"HTTP Range MP3 (Future R2)"| R2["Cloudflare R2 / S3 (Card 005)"]
    Caddy -->|"/api/*, /hubs/*, /media/*"| API[".NET 10 LTS API + SignalR Hub + Cookie Auth"]
    API -->|"PostgreSignalR LISTEN/NOTIFY + Auth/Profiles + Data Protection Keys + Npgsql Bulk Persistence"| PG[("PostgreSQL 17 (Railway Plugin)")]
    Flyway["Flyway 13 Migrator"] -->|"Schema Migrations (V1..VN)"| PG
```

### Solution Structure

| Path | Purpose | Card |
| :--- | :--- | :--- |
| `Musically.sln` | Root .NET 10 solution | `001` (Done) |
| `Directory.Packages.props` | Central NuGet version management | `001` (Done) |
| `Musically.API/` | ASP.NET Core `.NET 10` Web API, SignalR `GameHub`, in-memory room engine, background services | `001`–`003` |
| `Musically.Tests/` | `xUnit` unit & integration tests (sanitizer, reveal scheduler, Damerau-Levenshtein, scorer) | `001`–`003` |
| `Musically.Web/` | `Vue 3 + TypeScript + Vite + Pinia + Bootstrap 5` Host & Player SPA | `001`, `004` |
| `Musically.Database/` | `Flyway 13` migrations (`migrations/`) and local-only repeatable seeds (`seeds/`) | `001`, `002` |
| `Musically.LoadTest/` | Console load-test harness (20 simulated Hosts + 2,000 Players) | `006` |
| `build/` | Dockerfiles (`API`, `Web` + `Caddyfile`, `Flyway`), `docker-compose.yaml`, Railway JSON manifests | `001` (Done) |

---

## 2. Three Non-Negotiable Hot-Path Rules

To prevent server stalls and UI freezes during 100-player guess bursts in 20+ concurrent rooms:

1. **Zero Synchronous DB I/O on the Hot Path:** Active round state, reveal masks, decay timers, and guess matching execute 100% in memory inside `RoomRuntimeState` on the owning server instance. Database writes happen asynchronously via `Channel<RoundSolveEvent>` or at round boundaries.
2. **Asymmetric Delta-Only Broadcasting:** Rooms are split into `room:{roomCode}:host` and `room:{roomCode}:players`. Players receive only tiny deltas (e.g., `RevealCharacters` with `{ index, char }`), never full player rosters or complete snapshots on every tick.
3. **Non-Blocking Hub Execution:** SignalR Hub methods validate input, acquire the room's `SemaphoreSlim(1, 1)`, mutate in-memory state, enqueue persistence/outbound dispatches, release the semaphore in `finally`, and return immediately.

---

## 3. Real-Time Messaging & `PostgreSignalR` Backplane

### 3.1 Backplane Configuration
Configure `PostgreSignalR` using the **single** DI-registered `NpgsqlDataSource` (do **not** construct a second pool), `ChannelRouting.Shared`, and the payload table fallback strategy:

```csharp
// Reuse the single registered NpgsqlDataSource from DI (never create a second pool)
NpgsqlDataSource dataSource = builder.Services.BuildServiceProvider()
    .GetRequiredService<NpgsqlDataSource>();
// Or instantiate once, call builder.Services.AddSingleton(dataSource), and pass to AddPostgresBackplane

builder.Services.AddSignalR()
    .AddPostgresBackplane(dataSource, options =>
    {
        options.Prefix = "musictrivia";
        options.ChannelRouting = ChannelRouting.Shared;
    })
    .AddBackplaneTablePayloadStrategy(options =>
    {
        options.AutomaticCleanup = true;
        options.AutomaticCleanupTtlMs = 5000;
        options.AutomaticCleanupIntervalMs = 60000;
    });
```

* **Why `ChannelRouting.Shared`:** With 2,000 players joining and leaving room groups, `PerTarget` routing generates heavy `LISTEN`/`UNLISTEN` churn on PostgreSQL. `Shared` routing uses fixed hub-level channels.
* **Uniformity Invariant:** All API replicas sharing `options.Prefix = "musictrivia"` **must** use `ChannelRouting.Shared`.
* **Payload Budget (`< 1 KB` Deltas / `< 4 KB` Summaries):** PostgreSQL `NOTIFY` enforces an `8,000-byte` payload limit. Per-tick (`RevealCharacters`) and per-guess events must remain `< 1 KB`. `RoundEnded` and `RoomRosterUpdated` cap player lists to **Top 15** (`< 4 KB`, well under 8,000 bytes). `Clients.Caller` responses (such as `FullStateSync`) deliver directly on the local connection without traversing `PostgreSignalR`.

### 3.2 SignalR Group Topology, Transport Pinning & CSWSH Protection
* `room:{roomCode}:host` — Authenticated Host connection(s); receives `LoadTrack`, `PlayerSolvedNotification`, `RoomRosterUpdated` (Top 15), and shared round events.
* `room:{roomCode}:players` — All active Player connections; receives lightweight delta-only events (`RoundStarted`, `RevealCharacters`, `RoundPaused`, `RoundResumed`, `RoundEnded` Top 15).
* `Clients.Caller` — Private local responses (`GuessAccepted`, `GuessRejected`, `FullStateSync`).
* **Client Transport Pinning:** Clients connect with `skipNegotiation: true` and `transport: HttpTransportType.WebSockets` so Railway's proxy routes directly to a single WebSocket backend connection without HTTP negotiate stickiness issues.
* **WebSocket `Origin` Validation (CSWSH Guard):** ASP.NET Core `UseCors()` does **not** enforce `Origin` checks on WebSocket upgrades (`GET /hubs/game`). Dedicated middleware must validate the `Origin` header on `/hubs/*` upgrade requests against configured allowed origins (or the forwarded host origin), rejecting unknown origins with `403`. Never fall back to `AllowAnyOrigin()`.
* **Caddy Reverse Proxy:** `build/Dockerfiles/Caddyfile` configures `trusted_proxies static private_ranges` and proxies `/hubs/*` directly to the internal `.NET` API (`{$API_INTERNAL_URL}`), preserving WebSocket upgrades and `X-Forwarded-Proto: https`.

---

## 4. In-Memory Concurrency, Single-Replica v1 & Crash Recovery

> [!IMPORTANT]
> **Single-Replica v1 Scope (`numReplicas = 1`):** `PostgreSignalR` fans out **server → client** broadcasts across replicas, but it does **not** route **client → server** Hub invocations (`SubmitGuess`, `JoinRoomAsPlayer`, `SyncPlaybackTime`) to a specific owning replica. Running `numReplicas > 1` behind load-balanced Caddy/Railway would route ~50% of Hub calls to non-owning instances that do not hold `RoomRuntimeState`. Therefore, **v1 runs `numReplicas = 1`** active API replica (easily handling 20 rooms × 100 players = 2,000 concurrent WebSockets), and uses Postgres `owner_instance_id` / `heartbeat_utc` / `rounds` for **crash & deploy state reconstruction**. Scaling to `numReplicas > 1` in **v2** requires an owner-forwarding RPC layer (e.g., internal HTTP/gRPC forwarding via `rooms.owner_address` or Microsoft Orleans virtual actors).

* Each active row in `rooms` stores `owner_instance_id` (populated from `RAILWAY_REPLICA_ID`, falling back to `Environment.MachineName`) and `heartbeat_utc`.
* `RoomTickHostedService` executes a `PeriodicTimer(TimeSpan.FromMilliseconds(250))` iterating over active rooms in `ConcurrentDictionary<string, RoomRuntimeState>`.
* On startup or failover (`heartbeat_utc` stale `> 5 seconds`), the API claims the room (`UPDATE rooms SET owner_instance_id = @self, heartbeat_utc = now() WHERE room_code = @code AND (owner_instance_id = @self OR heartbeat_utc < now() - interval '5 seconds')`), deterministically reconstructs `RoomRuntimeState` and `RevealSchedule` from `rounds` + `room_players`, and emits any catch-up `RevealCharacters` deltas missed during the restart window.
* **Per-Room State Isolation:** Every `RoomRuntimeState` owns a dedicated `SemaphoreSlim(1, 1)` guarding mutable round state (`Status`, `StartedAtUtc`, `PausedAtUtc`, `PausedDurationMs`, `DriftAdjustmentMs`, `LastKnownAudioOffsetMs`, `RevealedIndices`, `RevealedMask`, `SolvedPlayerIds`, `PlayerCooldowns`, `PlayerScores`). Static round config (`RoundId`, `TrackId`, `RevealSeed`, `NormalizedTitle`, `DisplayTitle`, `DisplayArtist`, `RevealSchedule`) is immutable for the round.

---

## 5. Host-to-Client Synchronization & Round State Machine

```mermaid
stateDiagram-v2
    [*] --> Lobby
    Lobby --> Buffering: Host StartNextRound
    Buffering --> Playing: Host ConfirmPlaybackStarted (audio playing event)
    Playing --> Paused: Heartbeat > 6s OR Host disconnect + 3s grace
    Paused --> Playing: Host ResumePlayback (after user gesture)
    Playing --> RoundSummary: Elapsed >= durationMs OR ActivePlayers > 0 & all active solved
    RoundSummary --> Buffering: Host StartNextRound
    RoundSummary --> Finished: Final round complete
    Finished --> [*]
```

```mermaid
sequenceDiagram
    participant H as Host Browser
    participant Hub as GameHub / RoomEngine
    participant Tick as RoomTickHostedService
    participant P as Players Group

    H->>Hub: StartNextRound(roomCode, hostToken)
    Hub-->>H: LoadTrack(roundId, audioUrl, 30000)
    Note over H: HTML5 audio buffers & starts playing
    H->>Hub: ConfirmPlaybackStarted(roomCode, hostToken, roundId)
    Hub->>H: RoundStarted(roundId, roundNo, total, initialMask, 30000)
    Hub->>P: RoundStarted(roundId, roundNo, total, initialMask, 30000)
    loop Every 250ms (while Playing)
        Tick->>H: RevealCharacters(roundId, deltas)
        Tick->>P: RevealCharacters(roundId, deltas)
    end
    loop Every 2,000ms during playback
        H->>Hub: SyncPlaybackTime(roomCode, hostToken, roundId, audioMs)
        Note over Hub: If |audioMs - elapsed| > 400ms, update DriftAdjustmentMs
    end
    Note over Hub,P: If Host disconnects >3s or heartbeat >6s -> RoundPaused; Host ResumePlayback -> RoundResumed
    P->>Hub: SubmitGuess(roomCode, playerSessionId, roundId, guess)
    Hub-->>P: GuessAccepted(...) / GuessRejected(...)
    Hub-->>H: PlayerSolvedNotification(...)
    Note over Tick: At durationMs or all active solved
    Tick->>H: RoundEnded(roundId, title, artist, top15Leaderboard)
    Tick->>P: RoundEnded(roundId, title, artist, top15Leaderboard)
```

---

## 6. Gameplay Algorithms (Pure & Unit-Testable)

All gameplay rules live in pure C# services with zero I/O so they are deterministically tested in `Musically.Tests`:

1. **Title Sanitizer:** Iteratively strips trailing parenthetical/bracketed tags and hyphenated suffixes matching `\b(feat\.|ft\.|remaster|radio edit|version|live|deluxe|bonus)\b` (case-insensitive, word-bounded).
2. **Weighted Reveal Scheduler:**
   * `0 ms`: Reveals all non-alphanumeric characters (spaces, punctuation, `'`, `&`).
   * `0 – 4,000 ms`: Zero letters or digits revealed.
   * `4,000 – 24,000 ms`: Reveals ~75% of alphanumeric positions evenly spaced (`~1.2–1.8s` cadence scaled to length, guarding 1–2 char titles), prioritizing low-frequency consonants/digits (`Q, Z, X, J, K, V, W, Y, 0–9`) before common letters (`E, T, A, O, I, N, S`). Tracks `RevealedIndices` so backward drift adjustments never re-emit duplicate deltas.
   * `24,000 – 28,000 ms`: Rapidly reveals all remaining characters before round end.
3. **Guess Normalizer & Damerau-Levenshtein Matcher:**
   * Normalize: lowercase, strip diacritics (`FormD`), strip punctuation (`'`, `.`, `!`, `?`, `-`, `&`, `,`, `:`), collapse whitespace; evaluate `min(distance(guess, target), distance(guess, targetWithoutLeadingThe))`.
   * Thresholds: length `<= 4` -> distance `0`; length `5–9` -> distance `<= 1`; length `>= 10` -> distance `<= 2`.
4. **Decay Scorer:** Clamp `effectiveElapsedMs` to `[0, durationMs]`:
   $$\text{Points} = \max\left(150, \left\lfloor 1000 - \left(\frac{\text{clampedElapsedMs}}{\text{durationMs}} \times 850\right) \right\rfloor\right)$$

---

## 7. PostgreSQL Schema & Proposed Refinements Over Draft Spec

The draft spec defines 4 tables (`rooms`, `room_players`, `tracks`, `round_results`). During architecture review, **two schema refinements** were identified for correctness and replica failover:

> [!IMPORTANT]
> **Schema Refinement #1 — Composite Primary Key on `round_results`:**  
> The draft spec lists `round_results: round_id (PK), ..., player_session_id`. Because multiple players solve the *same* `round_id`, `round_id` alone cannot be the primary key. We propose `PRIMARY KEY (round_id, player_session_id)` (plus `round_number` for display/audit).

> [!IMPORTANT]
> **Schema Refinement #2 — Persisting Active Round Metadata (`rounds` table):**  
> Spec §4.1 requires another replica to reconstruct `RoomRuntimeState` from Postgres if the owning replica crashes mid-round. Without storing the active round's `round_id`, `track_id`, `started_at_utc`, and `reveal_seed` in Postgres at `StartNextRound` / `ConfirmPlaybackStarted`, a failover replica cannot know which song is playing or reproduce the exact `RevealSchedule`. Adding a lightweight `rounds` table (written once per round transition — *never* per tick or per guess) makes failover deterministic.

### Proposed Core Tables (`V2__core_game_tables.sql` — Card `002`)

* **`users`**: `user_id` (`uuid PK DEFAULT gen_random_uuid()`), `email` (`text UNIQUE NOT NULL CHECK (email = lower(email))` — normalized lowercase), `password_hash` (`text NULL` — **Argon2id** PHC string `$argon2id$v=19$m=19456,t=2,p=1$...`; nullable for OAuth/Passkey-only users), `display_name` (`text NOT NULL`), `avatar_url` (`text`), `is_admin` (`boolean NOT NULL DEFAULT false`), `created_at_utc` (`timestamptz`), `updated_at_utc` (`timestamptz`)
* **`user_external_logins`** *(OAuth — Google + extensible providers)*: `provider` (`text`), `provider_key` (`text`), `user_id` (`uuid NOT NULL REFERENCES users(user_id) ON DELETE CASCADE`), `created_at_utc` (`timestamptz`), `PRIMARY KEY (provider, provider_key)`
* **`user_passkeys`** *(WebAuthn / FIDO2 credentials)*: `credential_id` (`bytea PK`), `user_id` (`uuid NOT NULL REFERENCES users(user_id) ON DELETE CASCADE`), `public_key` (`bytea NOT NULL`), `sign_count` (`bigint NOT NULL DEFAULT 0`), `transports` (`text[]`), `aaguid` (`uuid`), `is_backup_eligible` (`boolean NOT NULL DEFAULT false`), `is_backed_up` (`boolean NOT NULL DEFAULT false`), `friendly_name` (`text`), `created_at_utc` (`timestamptz`), `last_used_at_utc` (`timestamptz`)
* **`webauthn_challenges`** *(single-use challenge store)*: `challenge_id` (`uuid PK`), `challenge` (`bytea NOT NULL`), `purpose` (`text NOT NULL` — `register` | `login`), `user_id` (`uuid NULL REFERENCES users(user_id) ON DELETE CASCADE`), `expires_at_utc` (`timestamptz NOT NULL`)
* **`data_protection_keys`**: `key_id` (`uuid PK`), `friendly_name` (`text`), `xml` (`text NOT NULL`), `created_at_utc` (`timestamptz`) — persists ASP.NET Core Data Protection keys across deploys and replicas
* **`tracks`**: `track_id` (`uuid PK`), `raw_title`, `clean_title`, `artist_name`, `audio_url`, `duration_ms`, `is_active`, `created_at_utc`
* **`rooms`**: `room_code` (`varchar(12) PK`), `host_user_id` (`uuid NOT NULL REFERENCES users(user_id)`), `host_name`, `host_token_hash` (`text NOT NULL`), `status` (`text NOT NULL`), `current_round_number` (`int`), `total_rounds` (`int`), `owner_instance_id`, `heartbeat_utc`, `created_at_utc`
* **`rounds`**: `round_id` (`uuid PK`), `room_code` (`FK -> rooms`), `round_number` (`int`), `track_id` (`FK -> tracks`), `reveal_seed` (`int`), `started_at_utc` (`timestamptz`), `paused_at_utc` (`timestamptz NULL`), `paused_duration_ms` (`int NOT NULL DEFAULT 0`), `drift_adjustment_ms` (`int NOT NULL DEFAULT 0`), `last_known_audio_offset_ms` (`int NOT NULL DEFAULT 0`), `ended_at_utc` (`timestamptz`), `UNIQUE (room_code, round_number)`
* **`room_players`**: `room_code` (`FK -> rooms`), `player_session_id` (`text`), `public_player_id` (`uuid NOT NULL DEFAULT gen_random_uuid()`), `user_id` (`uuid NULL REFERENCES users(user_id)`), `display_name`, `total_score` (`int`), `is_connected` (`boolean`), `last_seen_utc` (`timestamptz`), `PRIMARY KEY (room_code, player_session_id)`
* **`round_results`**: `round_id` (`FK -> rounds`), `room_code` (`FK -> rooms`), `round_number` (`int NOT NULL`), `track_id` (`FK -> tracks`), `player_session_id` (`text`), `user_id` (`uuid NULL REFERENCES users(user_id)`), `points_awarded` (`int`), `solve_time_ms` (`int`), `created_at_utc` (`timestamptz`), `PRIMARY KEY (round_id, player_session_id)`

**Required Indexes (`V2__core_game_tables.sql`):**
* `UNIQUE INDEX ix_room_players_room_public_id ON room_players (room_code, public_player_id)`
* `INDEX ix_room_players_session_id ON room_players (player_session_id)` *(supports `claim-guest`)*
* `INDEX ix_room_players_user_id ON room_players (user_id) WHERE user_id IS NOT NULL`
* `INDEX ix_round_results_session_id ON round_results (player_session_id)` *(supports `claim-guest`)*
* `INDEX ix_round_results_user_id ON round_results (user_id) WHERE user_id IS NOT NULL`
* `INDEX ix_rooms_status_heartbeat ON rooms (status, heartbeat_utc)` *(supports crash recovery & TTL cleanup)*
* `INDEX ix_webauthn_challenges_expires ON webauthn_challenges (expires_at_utc)` *(supports expired challenge pruning)*

---

## 8. Asynchronous Persistence Pipeline

* `JoinRoomAsPlayer` ensures the `room_players` row exists (or `RoundPersistenceHostedService` upserts missing `room_players` first inside the batch transaction) so `round_results` and `total_score` updates never silently miss newly joined mid-round players.
* When a player solves a round, `GameHub.SubmitGuess` updates `RoomRuntimeState` immediately in memory (recording `AuthoritativeTotalScore` and cached `UserId`) and calls `TryWrite` on a `Channel<RoundSolveEvent>`.
* `RoundPersistenceHostedService` drains the channel in batches (every `500 ms` or `50` items, whichever comes first) and executes in a single Postgres transaction:
  1. `INSERT INTO round_results (...) ... ON CONFLICT (round_id, player_session_id) DO NOTHING` (using `COALESCE(@eventUserId, rp.user_id)` so mid-game `claim-guest` calls never drop buffered solves).
  2. Idempotent update `UPDATE room_players SET total_score = @authoritativeTotalScore, last_seen_utc = now() WHERE room_code = @roomCode AND player_session_id = @sid`.

---

## 9. Self-Hosted Authentication, Identity & Security

### 9.1 Self-Hosted Cookie Authentication (`.NET 10` + Postgres + Caddy)
* **Zero Third-Party Auth Vendor (`$0` MAU Ceiling):** User accounts, credentials, and profiles live in PostgreSQL (`users`, managed by Flyway + Dapper — no EF Core migration conflicts).
* **Memory-Hard Password Hashing (`Argon2id`):** Passwords are hashed using **Argon2id** (`m = 19456 KiB / 19 MiB`, `t = 2` iterations, `p = 1` lane, 128-bit random salt, 256-bit derived key) via an actively maintained PHC-capable library (`Isopoh.Cryptography.Argon2`) serialized in standard PHC string format (`$argon2id$v=19$m=19456,t=2,p=1$...`) behind `IPasswordHashingService` (supporting transparent parameter upgrades/rehash on login) with constant-time verification (`CryptographicOperations.FixedTimeEquals`).
* **Bounded Hashing Concurrency & Login Hardening:** To protect Railway container RAM and avoid SignalR thread-pool starvation during pre-game login bursts, Argon2id hashing/verification executes offloaded via `Task.Run` inside a bounded `SemaphoreSlim(4, 4)` (~76 MiB worst-case memory cap) with a short `WaitAsync` timeout (`503 Service Unavailable` + `Retry-After` on saturation). Rate limiting on `POST /api/auth/login` and `/api/auth/register` runs **before** acquiring the semaphore, unknown-email / null-hash login attempts execute a **dummy Argon2id verification** (eliminating timing side-channels), passwords follow a `12–128` character NIST policy, and login always returns a generic `"Invalid email or password"` error.
* **OAuth 2.0 / OIDC (Google + Extensible Providers):** Uses `Microsoft.AspNetCore.Authentication.Google` issuing the same `musically.auth` session cookie after callback verification, storing `(provider, provider_key)` in `user_external_logins`. Account linking by email occurs **only** when the provider explicitly confirms `email_verified = true` (preventing pre-hijacking). Requires `servers { trusted_proxies static private_ranges }` in `Caddyfile` and `UseForwardedHeaders` (`XForwardedProto`, `XForwardedHost`, `ForwardLimit = 2`, cleared `KnownIPNetworks`/`KnownProxies`) in `Musically.API` so Caddy/Railway TLS termination generates `https://` redirect URIs accurately.
* **Passkeys (WebAuthn / FIDO2):** Uses `Fido2NetLib` (`Fido2`) on `.NET 10` + `@simplewebauthn/browser` on Vue 3 against `user_passkeys`. Challenges are stored in `webauthn_challenges` and consumed atomically via `DELETE ... WHERE challenge_id = @id AND expires_at_utc > now() RETURNING *` (with periodic pruning of expired challenges and rate limiting on `/api/auth/passkey/login/options`). Enforces the WebAuthn L2/L3 `sign_count` check: fail only when `(storedSignCount > 0 || newSignCount > 0) && newSignCount <= storedSignCount` so synced cloud passkeys (Apple iCloud Keychain, Google Password Manager, 1Password) that always send `sign_count = 0` work reliably. Validates `Auth:Passkeys:ServerDomain` and `Auth:Passkeys:Origins`.
* **Same-Origin `HttpOnly` Cookies Across WebSockets:** Because Caddy serves `Musically.Web` and reverse-proxies `/api/*` and `/hubs/*` under the **same origin**, `AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(...)` issues an `HttpOnly`, `SameSite=Lax` cookie (`musically.auth`, `CookieSecurePolicy.Always` in non-Development and `SameAsRequest` in `Development` so local Safari works over `http://localhost:8080`) that browsers automatically send on REST calls and SignalR WebSocket upgrades (`skipNegotiation: true`).
* **Multi-Replica / Cross-Restart Cookie Encryption (`data_protection_keys`):** A lightweight Npgsql `IXmlRepository` persists ASP.NET Core Data Protection key-ring XML in `data_protection_keys`. Key rings are cached in memory and rotated automatically, so container restarts (and future replicas) decrypt auth cookies cleanly with zero hot-path DB calls.
* **CSRF Protection & Admin Bootstrap:** `SameSite=Lax` + `HttpOnly` cookies paired with `Origin`/header validation (`X-Requested-With` or ASP.NET Core Antiforgery) on state-changing `/api/*` endpoints (`401 Unauthorized` JSON on `OnRedirectToLogin`). Initial admin bootstrap requires `Auth__BootstrapAdminToken` alongside `Auth__BootstrapAdminEmail` **and** `NOT EXISTS (SELECT 1 FROM users WHERE is_admin = true)` (or verified-email OAuth / manual SQL) so unauthenticated registration cannot claim `is_admin`.

### 9.2 Hot-Path AuthZ & Guest-First Profile Model
* **Per-Method Hub Authorization (No Class-Level `[Authorize]`):** Do **not** place `[Authorize]` on the `GameHub` class itself—anonymous Guest Players must connect freely. Apply `[Authorize]` to **all 5 Host Hub methods** (`CreateRoom`, `JoinRoomAsHost`, `RecoverHostToken`, `StartNextRound`, `ConfirmPlaybackStarted`, `ResumePlayback`, `SyncPlaybackTime`) and verify `hostToken` + `host_user_id`.
* **Zero Hot-Path DB Lookups:** `Context.User` (`user_id` claim inside the in-memory decrypted cookie) is read **once** during `CreateRoom` or `JoinRoomAsPlayer` and cached in `RoomRuntimeState` (`UserId?`). `SubmitGuess` and `RoomTickHostedService` never query the database.
* **Public `playerId` vs. Secret `playerSessionId`:** Require CSPRNG UUIDv4 (`>= 128`-bit) format for `playerSessionId` (`localStorage`) and treat it as a secret bearer identifier—never broadcast it in `PlayerSummaryDto` or `PlayerSolvedNotification`. Broadcast the server-assigned `public_player_id` (`Guid`) instead.
* **Guest Session Claiming:** When a guest player registers or signs in, rate-limited `POST /api/profile/claim-guest` verifies the authenticated session cookie, validates UUIDv4 `playerSessionId`, updates any live `RoomRuntimeState` entry immediately, and atomically sets `user_id = @userId` on `room_players` and `round_results` where `user_id IS NULL`.

### 9.3 Additional Resilience & Operational Safeguards
* **Hashed Host Tokens & Tab Recovery:** `hostToken` is generated with `RandomNumberGenerator`, returned once to the Host client (`sessionStorage`), and stored as a SHA-256 hash (`host_token_hash`) in PostgreSQL and memory. If a Host loses `sessionStorage` mid-game, authenticated `RecoverHostToken(roomCode)` verifies `rooms.host_user_id == callerUserId` and rotates/reissues a fresh `hostToken`.
* **Host Autoplay Restrictions:** Mobile and desktop browsers block `<audio>.play()` without a prior user gesture. Both initial round start and post-refresh resume require an explicit user click (**Start Game** / **Resume Audio**) so browser autoplay succeeds reliably.
* **Room Cleanup TTL:** Inactive rooms older than a configurable TTL (e.g., 12 hours) are evicted from memory and archived/closed in Postgres (Card `007`).
