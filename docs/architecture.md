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
Configure `PostgreSignalR` with a shared `NpgsqlDataSource`, `ChannelRouting.Shared`, and the payload table fallback strategy:

```csharp
NpgsqlDataSource dataSource = new NpgsqlDataSourceBuilder(connectionString).Build();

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
* **Payload Budget (`< 1 KB`):** PostgreSQL `NOTIFY` enforces an `8,000-byte` payload limit. All per-tick (`RevealCharacters`) and per-guess broadcasts must stay well under `1 KB`; the payload table acts strictly as a safety net for rare large payloads (such as initial `FullStateSync`).

### 3.2 SignalR Group Topology & Transport Pinning
* `room:{roomCode}:host` — Authenticated Host connection(s); receives `LoadTrack`, `PlayerSolvedNotification`, `RoomRosterUpdated`, and shared round events.
* `room:{roomCode}:players` — All active Player connections; receives lightweight delta-only events (`RoundStarted`, `RevealCharacters`, `RoundEnded`).
* `Clients.Caller` — Private responses (`GuessAccepted`, `GuessRejected`, `FullStateSync`).
* **Client Transport Pinning:** Clients connect with `skipNegotiation: true` and `transport: HttpTransportType.WebSockets` so Railway's proxy routes directly to a single WebSocket backend connection without HTTP negotiate stickiness issues.
* **Caddy Reverse Proxy:** `build/Dockerfiles/Caddyfile` proxies `/hubs/*` directly to the internal `.NET` API (`{$API_INTERNAL_URL}`), preserving WebSocket upgrades natively in Caddy v2.

---

## 4. In-Memory Concurrency & Single-Owner Game Loop

While `PostgreSignalR` fans out messages across replicas, **only one replica may run the 250ms tick loop for a given room**:

* Each active row in `rooms` stores `owner_instance_id` (populated from `RAILWAY_REPLICA_ID`, falling back to `Environment.MachineName`) and `heartbeat_utc`.
* `RoomTickHostedService` executes a `PeriodicTimer(TimeSpan.FromMilliseconds(250))` iterating **only** over locally owned rooms in `ConcurrentDictionary<string, RoomRuntimeState>`.
* A background lease-renewal / failover scanner updates `heartbeat_utc` for owned rooms and allows another replica to atomically claim rooms whose `heartbeat_utc` is older than `5 seconds` (`UPDATE rooms SET owner_instance_id = @self, heartbeat_utc = now() WHERE room_code = @code AND heartbeat_utc < now() - interval '5 seconds'`).
* **Per-Room State Isolation:** Every `RoomRuntimeState` owns a dedicated `SemaphoreSlim(1, 1)` guarding mutable round state (`Status`, `StartedAtUtc`, `DriftAdjustmentMs`, `RevealedMask`, `SolvedPlayerIds`, `PlayerCooldowns`, `PlayerScores`). Static round config (`RoundId`, `TrackId`, `NormalizedTitle`, `DisplayTitle`, `DisplayArtist`, `RevealSchedule`) is immutable for the round.

---

## 5. Host-to-Client Synchronization & Round State Machine

```mermaid
stateDiagram-v2
    [*] --> Lobby
    Lobby --> Buffering: Host StartNextRound
    Buffering --> Playing: Host ConfirmPlaybackStarted (audio playing event)
    Playing --> Paused: Host disconnect / heartbeat timeout
    Paused --> Playing: Host reconnects + ConfirmPlaybackStarted / Resume
    Playing --> RoundSummary: Elapsed >= 30s OR all active players solved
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
    loop Every 250ms
        Tick->>H: RevealCharacters(roundId, deltas)
        Tick->>P: RevealCharacters(roundId, deltas)
    end
    loop Every 2s-5s during playback
        H->>Hub: SyncPlaybackTime(roomCode, hostToken, roundId, audioMs)
        Note over Hub: If |audioMs - elapsed| > 400ms, update DriftAdjustmentMs
    end
    P->>Hub: SubmitGuess(roomCode, playerSessionId, roundId, guess)
    Hub-->>P: GuessAccepted(...) / GuessRejected(...)
    Hub-->>H: PlayerSolvedNotification(...)
    Note over Tick: At 30,000ms or all solved
    Tick->>H: RoundEnded(roundId, title, artist, leaderboard)
    Tick->>P: RoundEnded(roundId, title, artist, leaderboard)
```

---

## 6. Gameplay Algorithms (Pure & Unit-Testable)

All gameplay rules live in pure C# services with zero I/O so they are deterministically tested in `Musically.Tests`:

1. **Title Sanitizer:** Strips parenthetical/bracketed tags and hyphenated suffixes matching `(feat\.|ft\.|remaster|radio edit|version|live|deluxe|bonus)` case-insensitively.
2. **Weighted Reveal Scheduler:**
   * `0 ms`: Reveals all non-alphanumeric characters (spaces, punctuation, `'`, `&`).
   * `0 – 4,000 ms`: Zero letters revealed.
   * `4,000 – 24,000 ms`: Reveals ~75% of letter positions evenly spaced (`~1.2–1.8s` cadence scaled to length), prioritizing low-frequency consonants (`Q, Z, X, J, K, V, W, Y`) before common letters (`E, T, A, O, I, N, S`).
   * `24,000 – 28,000 ms`: Rapidly reveals all remaining letters before `30,000 ms`.
3. **Guess Normalizer & Damerau-Levenshtein Matcher:**
   * Normalize: lowercase, strip diacritics (`FormD`), strip punctuation (`'`, `.`, `!`, `?`, `-`), collapse whitespace, optionally strip leading `"the "` if target starts with `"the "`.
   * Thresholds: length `<= 4` -> distance `0`; length `5–9` -> distance `<= 1`; length `>= 10` -> distance `<= 2`.
4. **Decay Scorer:**
   $$\text{Points} = \max\left(150, \left\lfloor 1000 - \left(\frac{\text{effectiveElapsedMs}}{30000} \times 850\right) \right\rfloor\right)$$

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

* **`users`**: `user_id` (`uuid PK DEFAULT gen_random_uuid()`), `email` (`text UNIQUE NOT NULL` — normalized lowercase), `password_hash` (`text NULL` — **Argon2id** PHC string `$argon2id$v=19$m=19456,t=2,p=1$...`; nullable for OAuth/Passkey-only users), `display_name` (`text NOT NULL`), `avatar_url` (`text`), `is_admin` (`boolean NOT NULL DEFAULT false`), `created_at_utc` (`timestamptz`), `updated_at_utc` (`timestamptz`)
* **`user_external_logins`** *(OAuth — Google + extensible providers)*: `provider` (`text`), `provider_key` (`text`), `user_id` (`uuid NOT NULL REFERENCES users(user_id) ON DELETE CASCADE`), `created_at_utc` (`timestamptz`), `PRIMARY KEY (provider, provider_key)`
* **`user_passkeys`** *(WebAuthn / FIDO2 credentials)*: `credential_id` (`bytea PK`), `user_id` (`uuid NOT NULL REFERENCES users(user_id) ON DELETE CASCADE`), `public_key` (`bytea NOT NULL`), `sign_count` (`bigint NOT NULL DEFAULT 0`), `transports` (`text[]`), `aaguid` (`uuid`), `is_backup_eligible` (`boolean NOT NULL DEFAULT false`), `is_backed_up` (`boolean NOT NULL DEFAULT false`), `friendly_name` (`text`), `created_at_utc` (`timestamptz`), `last_used_at_utc` (`timestamptz`)
* **`webauthn_challenges`** *(single-use multi-replica challenge store)*: `challenge_id` (`uuid PK`), `challenge` (`bytea NOT NULL`), `purpose` (`text NOT NULL` — `register` | `login`), `user_id` (`uuid NULL REFERENCES users(user_id) ON DELETE CASCADE`), `expires_at_utc` (`timestamptz NOT NULL`)
* **`data_protection_keys`**: `key_id` (`uuid PK`), `friendly_name` (`text`), `xml` (`text NOT NULL`), `created_at_utc` (`timestamptz`) — persists ASP.NET Core Data Protection keys so all API replicas encrypt/decrypt auth cookies consistently
* **`tracks`**: `track_id` (`uuid PK`), `raw_title`, `clean_title`, `artist_name`, `audio_url`, `duration_ms`, `is_active`, `created_at_utc`
* **`rooms`**: `room_code` (`varchar(12) PK`), `host_user_id` (`uuid NOT NULL REFERENCES users(user_id)`), `host_name`, `host_token_hash` (`text NOT NULL`), `status` (`text NOT NULL`), `current_round_number` (`int`), `total_rounds` (`int`), `owner_instance_id`, `heartbeat_utc`, `created_at_utc`
* **`rounds`**: `round_id` (`uuid PK`), `room_code` (`FK -> rooms`), `round_number` (`int`), `track_id` (`FK -> tracks`), `reveal_seed` (`int`), `started_at_utc` (`timestamptz`), `ended_at_utc` (`timestamptz`), `UNIQUE (room_code, round_number)`
* **`room_players`**: `room_code` (`FK -> rooms`), `player_session_id` (`text`), `public_player_id` (`uuid NOT NULL DEFAULT gen_random_uuid()`), `user_id` (`uuid NULL REFERENCES users(user_id)`), `display_name`, `total_score` (`int`), `is_connected` (`boolean`), `last_seen_utc` (`timestamptz`), `PRIMARY KEY (room_code, player_session_id)`
* **`round_results`**: `round_id` (`FK -> rounds`), `room_code` (`FK -> rooms`), `track_id` (`FK -> tracks`), `player_session_id` (`text`), `user_id` (`uuid NULL REFERENCES users(user_id)`), `points_awarded` (`int`), `solve_time_ms` (`int`), `created_at_utc` (`timestamptz`), `PRIMARY KEY (round_id, player_session_id)`

---

## 8. Asynchronous Persistence Pipeline

* When a player solves a round, `GameHub.SubmitGuess` updates `RoomRuntimeState` immediately in memory and calls `TryWrite` on a `Channel<RoundSolveEvent>` (carrying the cached `UserId` if signed in, or `null` for guests).
* `RoundPersistenceHostedService` drains the channel in batches (every `500 ms` or `50` items, whichever comes first) and executes a single bulk `INSERT INTO round_results (round_id, room_code, track_id, player_session_id, user_id, points_awarded, solve_time_ms, created_at_utc) ... ON CONFLICT (round_id, player_session_id) DO NOTHING` plus an aggregated `UPDATE room_players SET total_score = ...` in a single Postgres transaction via Npgsql.
* This keeps database IOPS flat even if 1,000 players solve simultaneously.

---

## 9. Self-Hosted Authentication, Identity & Security

### 9.1 Self-Hosted Cookie Authentication (`.NET 10` + Postgres + Caddy)
* **Zero Third-Party Auth Vendor (`$0` MAU Ceiling):** User accounts, credentials, and profiles live in PostgreSQL (`users`, managed by Flyway + Dapper — no EF Core migration conflicts).
* **Memory-Hard Password Hashing (`Argon2id`):** Passwords are hashed using **Argon2id** (`m = 19456 KiB / 19 MiB`, `t = 2` iterations, `p = 1` lane, 128-bit random salt, 256-bit derived key) serialized in standard PHC string format (`$argon2id$v=19$m=19456,t=2,p=1$...`) behind an `IPasswordHashingService` (supporting transparent parameter upgrades/rehash on login) with constant-time verification (`CryptographicOperations.FixedTimeEquals`).
* **Bounded Hashing Concurrency & Login Hardening:** To protect Railway container RAM and avoid SignalR thread-pool starvation during pre-game login bursts, Argon2id hashing/verification executes offloaded with a bounded `SemaphoreSlim(4, 4)` (~76 MiB worst-case memory cap). Enforce a NIST-aligned `12–128` character password policy, per-IP and per-normalized-email rate limiting on `POST /api/auth/login` and `/api/auth/register`, and generic `"Invalid email or password"` responses.
* **OAuth 2.0 / OIDC (Google + Extensible Providers):** Uses `Microsoft.AspNetCore.Authentication.Google` issuing the same `musically.auth` session cookie after callback verification, storing `(provider, provider_key)` in `user_external_logins`. Account linking by email occurs **only** when the provider explicitly confirms `email_verified = true` (preventing pre-hijacking). Requires `UseForwardedHeaders` (`XForwardedProto`, `XForwardedHost`) so Caddy/Railway TLS termination generates `https://` redirect URIs accurately.
* **Passkeys (WebAuthn / FIDO2):** Uses `Fido2NetLib` (`Fido2`) on `.NET 10` + `@simplewebauthn/browser` on Vue 3 against `user_passkeys`. Registration/login challenges are persisted in `webauthn_challenges` and consumed atomically with `DELETE ... WHERE challenge_id = @id AND expires_at_utc > now() RETURNING *` so multi-replica API instances prevent challenge replay without sticky sessions. Enforces `sign_count` monotonicity checks and `Auth:Passkeys:ServerDomain` / `Auth:Passkeys:Origins` validation.
* **Same-Origin `HttpOnly` Cookies Across WebSockets:** Because Caddy serves `Musically.Web` and reverse-proxies `/api/*` and `/hubs/*` under the **same origin**, `AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(...)` issues an `HttpOnly`, `Secure`, `SameSite=Lax` cookie (`musically.auth`) that browsers automatically send on both REST calls and SignalR WebSocket upgrades (`skipNegotiation: true`). No `?access_token=` query strings or token-in-log redaction hazards exist.
* **Multi-Replica Cookie Encryption (`data_protection_keys`):** A lightweight Npgsql `IXmlRepository` persists ASP.NET Core Data Protection key-ring XML in `data_protection_keys`. Key rings are cached in memory per replica and rotated automatically, so multiple Railway `API` replicas decrypt auth cookies identically with zero hot-path DB calls.
* **CSRF Protection:** `SameSite=Lax` + `HttpOnly` + `Secure` cookies paired with `Origin`/header validation (`X-Requested-With` or ASP.NET Core Antiforgery) on state-changing `/api/*` endpoints. API routes return `401 Unauthorized` (never HTML redirects) on `OnRedirectToLogin`.

### 9.2 Hot-Path AuthZ & Guest-First Profile Model
* **Per-Method Hub Authorization (No Class-Level `[Authorize]`):** Do **not** place `[Authorize]` on the `GameHub` class itself—anonymous Guest Players must connect freely. Apply `[Authorize]` selectively to `CreateRoom`, and validate `hostToken` + `host_user_id` on host control methods (`StartNextRound`, `ConfirmPlaybackStarted`, `SyncPlaybackTime`).
* **Zero Hot-Path DB Lookups:** `Context.User` (`user_id` claim inside the in-memory decrypted cookie) is read **once** during `CreateRoom` or `JoinRoomAsPlayer` and cached in `RoomRuntimeState` (`UserId?`). `SubmitGuess` and `RoomTickHostedService` never query the database.
* **Public `playerId` vs. Secret `playerSessionId`:** Treat `playerSessionId` (`localStorage`) as a secret bearer identifier—never broadcast it in `PlayerSummaryDto` or `PlayerSolvedNotification`. Broadcast the server-assigned `public_player_id` (`Guid`) instead.
* **Guest Session Claiming:** When a guest player registers or signs in, `POST /api/profile/claim-guest` verifies the authenticated session cookie and atomically sets `user_id = @userId` on `room_players` and `round_results` matching their `playerSessionId` where `user_id IS NULL`.

### 9.3 Additional Resilience & Operational Safeguards
* **Hashed Host Tokens:** `hostToken` is generated with `RandomNumberGenerator`, returned once to the Host client (`sessionStorage`), and stored as a SHA-256 hash (`host_token_hash`) in PostgreSQL and memory.
* **Host Autoplay Restrictions:** Mobile and desktop browsers block `<audio>.play()` without a prior user gesture. The Host view includes an explicit **"Start Game / Enable Audio"** interaction before Round 1 so subsequent round `<audio>` plays succeed reliably.
* **Room Cleanup TTL:** Inactive rooms older than a configurable TTL (e.g., 12 hours) are evicted from memory and archived/closed in Postgres (Card `007`).
