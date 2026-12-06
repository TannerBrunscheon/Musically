# Proposed Technical Architecture

> **Status:** Proposed for Review (`Card 001`)  
> **Companion Docs:** [Requirements](requirements.md) · [SignalR Contract](signalr-contract.md) · [Implementation Plan](implementation-plan.md)

---

## 1. System Topology (Railway & Docker)

Musically follows the same clean 2-service + database deployment pattern used in `TeeTimeTally`, adapted for stateful in-memory game loops and WebSocket fan-out:

```mermaid
flowchart TD
    Host["Host Browser (Vue 3 + HttpOnly Cookie + IHostAudioPlayer)"] -->|"Same-Origin HTTPS + WSS (skipNegotiation)"| Caddy["Web Service (Caddy 2 + Vue 3 Static SPA)"]
    Players["50-100 Player Browsers per Room (Guest or HttpOnly Cookie)"] -->|"Same-Origin HTTPS + WSS (skipNegotiation)"| Caddy
    Host <-->|"OIDC Redirects via /api/auth/*"| Caddy
    Players <-.->|"Optional OIDC Redirects via /api/auth/*"| Caddy
    Host <-.->|"Optional Spotify Web Playback SDK (DRM)"| Spotify["Spotify Audio & Web API (Host Premium)"]
    Host -.->|"Future R2 / CDN Audio"| R2["Cloudflare R2 / S3 (Optional Provider)"]
    Caddy -->|"/api/*, /hubs/*, /media/*"| API[".NET 11 API + SignalR Hub + OIDC BFF + IMusicProvider"]
    API <-->|"OIDC Code + PKCE + /oidc/me"| Logto["Shared Self-Hosted Logto (Standalone Identity Project :3001 / Console :3002)"]
    API -.->|"Playlist Lookup & Token Refresh"| Spotify
    API -->|"PostgreSignalR LISTEN/NOTIFY + Users + Data Protection Keys + Npgsql Bulk Persistence"| PG[("PostgreSQL 17 (Railway Plugin)")]
    Flyway["Flyway 13 Migrator"] -->|"Schema Migrations (V1..VN)"| PG
```

### Solution Structure

| Path | Purpose | Card |
| :--- | :--- | :--- |
| `Musically.sln` | Root .NET 11 solution | `001` (Done) |
| `Directory.Packages.props` | Central NuGet version management | `001` (Done) |
| `Musically.API/` | ASP.NET Core `.NET 11` Web API, SignalR `GameHub`, in-memory room engine, background services | `001`–`003` |
| `Musically.Tests/` | `xUnit` unit & integration tests (sanitizer, reveal scheduler, Damerau-Levenshtein, scorer) | `001`–`003` |
| `Musically.Web/` | `Vue 3 + TypeScript + Vite + Pinia + Bootstrap 5` Host & Player SPA | `001`, `004` |
| `Musically.Database/` | `Flyway 13` migrations (`migrations/`) and local-only repeatable seeds (`seeds/`) | `001`, `002` |
| `Musically.LoadTest/` | Console load-test harness (20 simulated Hosts + 2,000 Players) | `006` |
| `build/` & `.railway/` | Dockerfiles (`API`, `Web` + `Caddyfile`, `Flyway`), `docker-compose.yaml`, and Railway IaC (`.railway/railway.ts`) | `001` (Done) |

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
    RoundSummary --> Finished: Host FinishGame / Final round complete (GameEnded)
    Finished --> [*]
```

```mermaid
sequenceDiagram
    participant H as Host Browser
    participant Hub as GameHub / RoomEngine
    participant Tick as RoomTickHostedService
    participant P as Players Group

    H->>Hub: StartNextRound(roomCode, hostToken)
    Hub-->>H: LoadTrack(roundId, audioUrl, 60000)
    Note over H: HTML5 audio buffers & starts playing at 0 ms
    H->>Hub: ConfirmPlaybackStarted(roomCode, hostToken, roundId)
    Hub->>H: RoundStarted(roundId, roundNo, total, initialTitleMask, initialArtistMask, 60000)
    Hub->>P: RoundStarted(roundId, roundNo, total, initialTitleMask, initialArtistMask, 60000)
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
    Hub-->>P: GuessAccepted(target, ...) / GuessRejected(...)
    Hub-->>H: PlayerSolvedNotification(target, ...)
    Note over Tick: At durationMs or all active solved both Title & Artist
    Tick->>H: RoundEnded(roundId, title, artist, top15Leaderboard)
    Tick->>P: RoundEnded(roundId, title, artist, top15Leaderboard)
```

---

## 6. Gameplay Algorithms (Pure & Unit-Testable)

All gameplay rules live in pure C# services with zero I/O so they are deterministically tested in `Musically.Tests`:

1. **Title Sanitizer:** Iteratively strips trailing parenthetical/bracketed tags and hyphenated suffixes matching `\b(remaster(?:ed|ing|s)?|radio edit|version|live|deluxe|bonus)\b` (case-insensitive, word-bounded) while preserving featured artist credits (`feat.`, `ft.`, `featuring`).
2. **Unified Title + Artist Reveal Scheduler (`BuildCombined`):**
   * `0 ms`: Reveals all non-alphanumeric characters (spaces, punctuation, `'`, `&`, `.`, `$`) across both Title and Artist masks.
   * `0 – 8,000 ms` (`4/30` of `durationMs`): Zero letters or digits revealed.
   * `8,000 – 48,000 ms` (`24/30` of `durationMs`): Pools Title and Artist characters into **one shared frequency-tiered shuffled bag** (mixing reveals between both boards), prioritizing low-frequency consonants/digits (`Q, Z, X, J, K, V, W, Y, 0–9`) before common letters (`E, T, A, O, I, N, S`). Tracks `RevealedIndices` / `RevealedArtistIndices` so backward drift adjustments never re-emit duplicate deltas.
   * `48,000 – 56,000 ms` (`28/30` of `durationMs`): Rapidly reveals all remaining characters across both boards before round end.
3. **Dual-Target Guess Normalizer & Damerau-Levenshtein Matcher:**
   * Normalize: lowercase, strip diacritics (`FormD`), strip punctuation (`'`, `.`, `!`, `?`, `-`, `&`, `,`, `:`, `$`), collapse whitespace; evaluate against both space-collapsed and space-stripped forms of `target` and `targetWithoutLeadingThe` (and comma/featured-split credited artists on Artist checks).
   * Separate solves in any order (`Title` first or `Artist` first); each guess tries matching unsolved targets without auto-solving both.
   * Thresholds: length `<= 4` -> distance `0`; length `5–9` -> distance `<= 1`; length `>= 10` -> distance `<= 2`.
4. **Decay Scorer:** Clamp `effectiveElapsedMs` to `[0, durationMs]`:
   $$\text{PartPoints} = \max\left(75, \left\lfloor 500 - \left(\frac{\text{clampedElapsedMs}}{\text{durationMs}} \times 425\right) \right\rfloor\right)$$
   (`1,000` points maximum / `150` minimum when solving both Title and Artist).

---

## 6.1 Pluggable Music Providers & Host Playback Architecture

Game state, reveal ticks, and Player clients are completely decoupled from where audio originates:

* **Backend `IMusicProvider` (`Musically.API`):**
  * `LocalDemoMusicProvider` (`provider_type = "local"`): Built-in royalty-free/public-domain MP3 seed pack served over `/media/{trackId}` (`EnableRangeProcessing: true`, `encode` excluded in `Caddyfile`). Works out of the box with zero external accounts.
  * `SpotifyMusicProvider` (`provider_type = "spotify"`): Lets an authenticated Host link their **Spotify Premium** account (`user_music_connections`), list their playlists (`GET /api/music/spotify/playlists`), sanitize titles with `TitleSanitizer`, and resolve `spotify:track:<id>` URIs + `startOffsetMs` for `LoadTrack`.
  * **Extension Seam:** Future providers (`apple_music`, `itunes`, `deezer`, `r2`, `local_folder`) implement `IMusicProvider` and register in DI without touching `GameHub` or `RoomTickHostedService`.
* **Frontend `IHostAudioPlayer` (`Musically.Web`):**
  * `Html5AudioPlayer`: Plays `/media/{trackId}` or CDN URLs (`local` / `r2` / `itunes` / `deezer`) via HTML5 `<audio>`, firing `ConfirmPlaybackStarted` on `playing`.
  * `SpotifyWebPlaybackPlayer`: Wraps the **Spotify Web Playback SDK** on desktop Host browsers (requiring EME/DRM support and Spotify Premium), requesting short-lived tokens from `GET /api/music/spotify/token`, invoking `ConfirmPlaybackStarted` only on `player_state_changed` where `!state.paused`, expected URI is loaded, and `state.position` is advancing past `startOffsetMs`, and reporting **round-relative** `SyncPlaybackTime` (`roundAudioElapsedMs = currentAudioPositionMs - startOffsetMs`) every `2,000 ms`.
* **Summary Screen Fade-to-Buffer:** On `RoundEnded`, the active `IHostAudioPlayer` continues playing through `RoundSummary` (winner + cumulative standings reveal) and executes a quick clean audio fade-out into the next track's `LoadTrack`/`Buffering` (or stops cleanly on `GameEnded`).
* **Spotify Developer Requirements:** Scopes `streaming user-read-email user-read-private playlist-read-private playlist-read-collaborative user-modify-playback-state`. Local redirect URIs **must** use **`127.0.0.1`** (`http://127.0.0.1:8080/api/music/spotify/callback`)—Spotify rejects `localhost`.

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

* **`users`**: `user_id` (`uuid PK DEFAULT gen_random_uuid()`), `logto_subject` (`text UNIQUE NOT NULL`), `email` (`text NULL CHECK (email IS NULL OR email = lower(email))` — normalized lowercase), `display_name` (`text NOT NULL`), `avatar_url` (`text`), `is_admin` (`boolean NOT NULL DEFAULT false`), `created_at_utc` (`timestamptz`), `updated_at_utc` (`timestamptz`)
* **`data_protection_keys`**: `key_id` (`uuid PK`), `friendly_name` (`text`), `xml` (`text NOT NULL`), `created_at_utc` (`timestamptz`) — persists ASP.NET Core Data Protection keys so auth cookies and OIDC correlation/nonce cookies survive deploys and restarts
* **`tracks`**: `track_id` (`uuid PK`), `provider_type` (`text NOT NULL DEFAULT 'local'`), `external_track_id` (`text NULL`), `raw_title`, `clean_title`, `artist_name`, `album_art_url` (`text NULL`), `audio_url` (`text NULL` — populated for `local`/`r2`, `NULL` for `spotify`), `start_offset_ms` (`int NOT NULL DEFAULT 0`), `duration_ms` (`int NOT NULL DEFAULT 30000`), `is_active`, `created_at_utc`
* **`user_music_connections`** *(Host music provider OAuth tokens, e.g. Spotify Premium)*: `user_id` (`uuid NOT NULL REFERENCES users(user_id) ON DELETE CASCADE`), `provider_type` (`text NOT NULL`), `external_account_id` (`text NOT NULL`), `encrypted_refresh_token` (`text NOT NULL` — encrypted via ASP.NET Core `IDataProtector` backed by `data_protection_keys`), `scopes` (`text NOT NULL`), `updated_at_utc` (`timestamptz NOT NULL`), `PRIMARY KEY (user_id, provider_type)`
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
* `UNIQUE INDEX ix_tracks_provider_external_id ON tracks (provider_type, external_track_id) WHERE external_track_id IS NOT NULL`

---

## 8. Asynchronous Persistence Pipeline

* `JoinRoomAsPlayer` ensures the `room_players` row exists (or `RoundPersistenceHostedService` upserts missing `room_players` first inside the batch transaction) so `round_results` and `total_score` updates never silently miss newly joined mid-round players.
* When a player solves a round, `GameHub.SubmitGuess` updates `RoomRuntimeState` immediately in memory (recording `AuthoritativeTotalScore` and cached `UserId`) and calls `TryWrite` on a `Channel<RoundSolveEvent>`.
* `RoundPersistenceHostedService` drains the channel in batches (every `500 ms` or `50` items, whichever comes first) and executes in a single Postgres transaction:
  1. `INSERT INTO round_results (...) ... ON CONFLICT (round_id, player_session_id) DO NOTHING` (using `COALESCE(@eventUserId, rp.user_id)` so mid-game `claim-guest` calls never drop buffered solves).
  2. Idempotent update `UPDATE room_players SET total_score = @authoritativeTotalScore, last_seen_utc = now() WHERE room_code = @roomCode AND player_session_id = @sid`.

---

## 9. Self-Hosted Logto OIDC BFF (`HttpOnly` Cookie), Identity & Security

### 9.1 Self-Hosted Logto + `.NET 11` OIDC BFF (Standalone `Identity` SSO Project)
* **Zero In-App Credential Management (`$0` MAU Fees):** Authentication UI, Email/Password (Argon2), Google/Apple/Discord OAuth, Passkeys/MFA, and Password Resets are handled by our standalone shared **Logto** SSO project on Railway (**`Identity`**, managed via Railway IaC in `TannerBrunscheon/Identity` — `logto-auth` on `:3001`, `logto-admin` on `:3002`, and dedicated Logto Postgres, shared with `TeeTimeTally` and future apps). `Musically.API` stores **zero passwords, OAuth secrets, or WebAuthn credentials**.
* **Server-Side OIDC BFF (`AddCookie` + `AddOpenIdConnect`):** Configure a **Traditional Web** application per environment in Logto (`Logto:Authority = https://logto-auth-production-1067af9e.up.railway.app/oidc` or `https://auth.<yourdomain>/oidc`, `Logto:ClientId`, `Logto:ClientSecret`). `Musically.API` registers `CookieAuthenticationDefaults.AuthenticationScheme` (`musically.auth`, `HttpOnly`, `SameSite=Lax`, `CookieSecurePolicy.Always` non-Dev / `SameAsRequest` Dev, `401` JSON on `/api/*` API challenges) paired with `OpenIdConnectDefaults.AuthenticationScheme` (`ResponseType = "code"`, `UsePkce = true`, `GetClaimsFromUserInfoEndpoint = true`, `CallbackPath = "/api/auth/callback"`, `SignedOutCallbackPath = "/api/auth/signout-callback"`).
* **Zero Browser Tokens & Zero Vue Auth SDK:** `Musically.Web` never installs an OIDC SDK and never handles JWTs or refresh tokens. Sign-in redirects to `/api/auth/login?returnUrl=...` (validated as strictly local: `StartsWith('/') && !StartsWith("//")` to prevent Open Redirects), and Caddy reverse-proxies `/api/*` and `/hubs/*` on the same origin so the `HttpOnly` cookie travels automatically on REST requests and SignalR WebSocket upgrades (`skipNegotiation: true`). Zero `?access_token=` query strings exist in WebSocket URLs or proxy logs.
* **Cross-Restart Cookie Encryption (`data_protection_keys`):** A lightweight Npgsql `IXmlRepository` persists ASP.NET Core Data Protection key-ring XML in `data_protection_keys`, keeping auth cookies and OIDC correlation/nonce cookies valid across Railway redeploys with zero hot-path DB calls.
* **Reverse Proxy Forwarded Headers, CSRF & CSWSH Guard:** `Caddyfile` configures `servers { trusted_proxies static private_ranges }` and `Musically.API` configures `UseForwardedHeaders` (`XForwardedProto`, `XForwardedHost`, `ForwardLimit = 2`, cleared `KnownIPNetworks`/`KnownProxies`) so OIDC redirect URIs resolve to `https://`. Mutating `/api/*` endpoints (`POST /api/auth/logout`, `PATCH /api/profile/me`, `POST /api/profile/claim-guest`, `/api/tracks`) verify `Origin`/custom header (`X-Requested-With` or Antiforgery), explicit `/hubs/*` WebSocket `Origin` validation rejects unrecognized origins (`403`), and `Musically.API` never falls back to `AllowAnyOrigin()`.
* **User Sync & Verified-Email Admin Bootstrap (`OnTokenValidated`):** During OIDC callback (`OnTokenValidated`), `Musically.API` upserts `users` (`logto_subject`, `email`, `display_name`, `avatar_url`) from Logto `/oidc/me` userinfo and attaches `user_id` + `is_admin` claims into the encrypted cookie. Optional `Auth__BootstrapAdminEmail` promotes the matching user to `is_admin = true` **only** when Logto `/oidc/me` confirms `email_verified = true` **and** `NOT EXISTS (SELECT 1 FROM users WHERE is_admin = true)` (or via manual SQL).

### 9.2 Hot-Path AuthZ & Guest-First Profile Model
* **Per-Method Hub Authorization (No Class-Level `[Authorize]`):** Do **not** place `[Authorize]` on the `GameHub` class itself—anonymous Guest Players must connect freely. Apply `[Authorize]` to **all** Host Hub methods (`CreateRoom`, `JoinRoomAsHost`, `RecoverHostToken`, `StartNextRound`, `ConfirmPlaybackStarted`, `ResumePlayback`, `SyncPlaybackTime`) and verify `hostToken` + `host_user_id`.
* **Zero Hot-Path DB Lookups:** `Context.User` (`user_id` claim inside the in-memory decrypted cookie) is read **once** during `CreateRoom` or `JoinRoomAsPlayer` and cached in `RoomRuntimeState` (`UserId?`). `SubmitGuess` and `RoomTickHostedService` never query the database.
* **Public `playerId` vs. Secret `playerSessionId`:** Require CSPRNG UUIDv4 (`>= 128`-bit) format for `playerSessionId` (`localStorage`) and treat it as a secret bearer identifier—never broadcast it in `PlayerSummaryDto` or `PlayerSolvedNotification`. Broadcast the server-assigned `public_player_id` (`Guid`) instead.
* **Guest Session Claiming:** When a guest player registers or signs in via Logto, rate-limited `POST /api/profile/claim-guest` verifies the authenticated BFF session cookie, validates UUIDv4 `playerSessionId`, updates any live `RoomRuntimeState` entry immediately, and atomically sets `user_id = @userId` on `room_players` and `round_results` where `user_id IS NULL`.

### 9.3 Additional Resilience & Operational Safeguards
* **Encrypted Music Provider Tokens:** `user_music_connections.encrypted_refresh_token` is encrypted at rest using ASP.NET Core `IDataProtector` (backed by `data_protection_keys`). Short-lived Spotify access tokens are returned solely to the authenticated Host via `GET /api/music/spotify/token` and are never exposed to Players.
* **Hashed Host Tokens & Tab Recovery:** `hostToken` is generated with `RandomNumberGenerator`, returned once to the Host client (`sessionStorage`), and stored as a SHA-256 hash (`host_token_hash`) in PostgreSQL and memory. If a Host loses `sessionStorage` mid-game, authenticated `RecoverHostToken(roomCode)` verifies `rooms.host_user_id == callerUserId` and rotates/reissues a fresh `hostToken`.
* **Host Autoplay Restrictions:** Mobile and desktop browsers block `<audio>.play()` without a prior user gesture. Both initial round start and post-refresh resume require an explicit user click (**Start Game** / **Resume Audio**) so browser autoplay succeeds reliably.
* **Room Cleanup TTL:** Inactive rooms older than a configurable TTL (e.g., 12 hours) are evicted from memory and archived/closed in Postgres (Card `007`).

---

## 10. Load Testing, Connection Ceiling & v2 Horizontal Scaling Gate (`Card 006`)

* **`Musically.LoadTest` Harness (`Musically.LoadTest/`):** Evaluates both **full-stack Docker Compose** (`20` Hosts × `50–100` Players = `1,000–2,000` concurrent `WebSockets` with `skipNegotiation: true`, simultaneous `--burst-window-ms 0` guess storms, mid-round API container `SIGKILL` crash/recovery, and PostgreSQL solve parity) and **remote deployments** (`https://musically-test.northforty.dev`) via manual `workflow_dispatch` GitHub Actions workflows (`.github/workflows/loadtest-runner-stack.yml`, `.github/workflows/loadtest-remote.yml`) and `scripts/run-loadtest.sh`.
* **PostgreSQL Connection Pool Cap:** `Musically.API` caps its default `NpgsqlDataSource` pool to `MaxPoolSize = 50` (when unset in `DBConnectionString`) so a `1,000–2,000`-player `JoinRoomAsPlayer` burst never exhausts PostgreSQL `max_connections = 100`.
* **v1 `numReplicas = 1` & v2 Horizontal Scaling Gate:** In v1, all mutable room state (`RoomRuntimeState`), `SemaphoreSlim(1,1)` guess arbitration, and the 250ms `RoomTickHostedService` live in memory on the single active API replica (`numReplicas = 1`). Before ever increasing `numReplicas > 1` in **v2**, client Hub mutations (`StartNextRound`, `SubmitGuess`, `SyncPlaybackTime`, `FinishGame`) **must** be routed to the room's `owner_instance_id` via an internal owner-forwarding RPC / virtual-actor routing layer—otherwise `PostgreSignalR` only fans out server->client broadcasts and non-owning replicas would reject or diverge room state.
