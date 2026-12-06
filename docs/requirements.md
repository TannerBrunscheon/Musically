# Requirements Specification (For Review)

> **Status:** Draft for Stakeholder Review (`Card 001`)  
> **Source Basis:** `Musical Trivia Game — Technical Architecture & Specification.txt`

---

## 1. Product Vision & Architectural Paradigm

**Musically** is a real-time, multiplayer, host-led musical Wheel-of-Fortune trivia game designed for live venues, parties, and remote watch-alongs.

### Core Paradigm: Host-Led Playback
* **Single Audio Source (Host):** Audio playback occurs exclusively on the **Host** browser client (e.g., plugged into venue speakers or screen-shared). Player devices **never** stream, download, or decode MP3 files.
* **Thin Interactive Clients (Players):** Players join via a room code on mobile or desktop browsers, watch progressive letter reveals (`_ _ _ _`), submit text guesses, and receive immediate personal scoring feedback and round leaderboards.
* **Why This Matters:** Keeping audio on one Host client eliminates client-to-client audio sync drift, cuts bandwidth dramatically, and keeps the player UI instantaneous under heavy concurrent guess bursts.

---

## 2. Actors & Personas

| Actor | Identity / Persistence | Primary Responsibilities |
| :--- | :--- | :--- |
| **Host** | Self-hosted **Logto** account via `.NET 11` OIDC BFF (`HttpOnly` cookie `musically.auth` + `users` record) + server-issued per-room `hostToken` (`sessionStorage`, SHA-256 hashed in DB) | Signs in via Logto to create rooms, starts rounds, drives HTML5 `<audio>` playback, emits playback heartbeats, views rich room telemetry (live guess feed, player count, scores). |
| **Player (Guest)** | Client-generated secret `playerSessionId` (`localStorage`, CSPRNG UUIDv4) + chosen `displayName` + server-assigned public `playerId` | Joins a room immediately via `roomCode` without signing in, views masked song title, submits text guesses within cooldown rules, reconnects seamlessly across refreshes. |
| **Player (Registered Profile)** | Self-hosted **Logto** account via `.NET 11` OIDC BFF (`HttpOnly` cookie + `users` record) linked to `playerSessionId` + public `playerId` | Plays with a persistent profile (`display_name`, `avatar_url`), accumulates lifetime stats (games played, rounds solved, average solve speed, total points), and can claim an active or recent guest `playerSessionId`. |
| **Admin / Catalog Manager** | Self-hosted **Logto** account with `is_admin = true` in `users` | Manages active track catalog (`tracks` table) and MP3 storage assets (local static files in PoC, Cloudflare R2 / S3 in production). |

---

## 3. Functional Requirements

### FR-1: Room Lifecycle & Membership
1. An authenticated **Host** (signed in via self-hosted Logto OIDC BFF) can create a new room (`CreateRoom(hostName, totalRounds = 10)`) and receive a unique `roomCode` and secret `hostToken`.
2. Players join an existing room using `roomCode`, `playerSessionId` (CSPRNG UUIDv4 / `>= 128`-bit), and `displayName` (`JoinRoomAsPlayer`) — either as an anonymous **Guest** or as a **signed-in Player** (automatically linking their `user_id` to their score and round results).
3. Both Host and Players receive a `FullStateSync` snapshot on initial join and on any reconnect (`JoinRoomAsHost` / `JoinRoomAsPlayer`).
4. Room roster updates (`RoomRosterUpdated`) report active player count and Top 15 players (using public `playerId`, never secret `playerSessionId`) to the Host without flooding all player clients on every join/leave.

### FR-2: Host-Led Audio Playback & Synchronization
1. When the Host triggers `StartNextRound`, the server resolves the next track via `IMusicProvider`, cleans metadata, pre-computes the deterministic reveal schedule, sets room status to `Buffering`, and sends `LoadTrack(roundId, providerType, playbackUri, startOffsetMs, durationMs)` exclusively to the Host.
2. The server **must not** start the round countdown or reveal letters until the Host's active `IHostAudioPlayer` confirms audio is genuinely playing:
   * **`Html5AudioPlayer` (`local`):** waits for the native `<audio>` `playing` event.
   * **`SpotifyWebPlaybackPlayer` (`spotify`):** waits for `player_state_changed` where `!state.paused`, the expected track URI is loaded, and `state.position` is advancing past `startOffsetMs`.
   The Host then invokes `ConfirmPlaybackStarted(roomCode, hostToken, roundId)`.
3. Once confirmed, the server sets `StartedAtUtc`, transitions status to `Playing`, and broadcasts `RoundStarted` to both Host and Players.
4. During playback, the Host invokes `SyncPlaybackTime(roomCode, hostToken, roundId, audioCurrentTimeMs)` every **2,000 ms**, always reporting **round-relative elapsed time** (`roundAudioElapsedMs = currentAudioPositionMs - startOffsetMs`) where playback starts from the beginning (`startOffsetMs = 0`). If `|roundAudioElapsedMs - serverElapsedMs| > 400 ms`, the server adjusts `DriftAdjustmentMs` (deduplicating already-revealed indices on backward drift).
5. **Pause, Resume & Summary Audio Fade-to-Buffer:** If `> 6,000 ms` elapse without a heartbeat or after a **3-second grace window** on Host `OnDisconnectedAsync`, the server transitions status to `Paused`, records `PausedAtUtc`, and broadcasts `RoundPaused`. Guesses submitted while `Paused` are rejected (`RoomPaused`). When the Host resumes (`ResumePlayback` after an explicit click-to-resume gesture on hard refresh), the server accumulates `PausedDurationMs` without resetting `StartedAtUtc` or wiping the board, and broadcasts `RoundResumed`. On `RoundEnded`, the Host's `IHostAudioPlayer` continues playing through `RoundSummary` and performs a quick clean audio fade-out into the next track's `LoadTrack`/`Buffering` (or stops cleanly on `GameEnded`).

### FR-3: Song Title Metadata Sanitization
Before generating masks or matching answers, the server iteratively strips trailing parenthetical/bracketed tags and hyphenated suffixes matching `\b(remaster(?:ed|ing|s)?|radio edit|version|live|deluxe|bonus)\b` *(case-insensitive, word-bounded so titles like `Oliver's Army` never match `live`)* while preserving featured artist credits (`feat.`, `ft.`, `featuring`). Players guess both the sanitized song title and the artist; the unedited `DisplayTitle` and `DisplayArtist` are revealed at `RoundEnded`.

### FR-4: Progressive Character Reveal Schedule (Unified Title + Artist Bag)
1. **0 ms (Immediate):** Non-alphanumeric characters (spaces, apostrophes, ampersands, punctuation) are revealed in both the initial **Title** and **Artist** masks immediately.
2. **0 ms – 8,000 ms (Pure Audio Window, proportional `4/30` of `durationMs`):** Zero letters or digits revealed.
3. **8,000 ms – 48,000 ms (Weighted Reveal Window, proportional `24/30` of `durationMs`):** Pool Title and Artist alphanumeric positions into **one shared frequency-tiered shuffled bag** (interleaving Title and Artist character reveals), prioritizing low-frequency consonants/digits (`Q, Z, X, J, K, V, W, Y, 0–9`) before high-frequency letters (`E, T, A, O, I, N, S`), revealing ~75% of combined characters evenly across the window.
4. **48,000 ms – 56,000 ms (Rapid Completion Window, proportional `28/30` of `durationMs`):** Rapidly reveal remaining hidden characters across both boards before the 1-minute round ends.

### FR-5: Independent Dual-Target Guessing (Title & Artist, Any Order), Cooldown & Fuzzy Matching
1. **Separate Solves in Any Order:** Players must guess **both** the Song Title and the Artist separately to finish a round (`AnyOrder`). Each submitted guess is checked against unsolved Title and/or Artist targets (never auto-solving both from a single guess). Repeating an already-solved target returns an informational rejection (`AlreadySolvedTitle` / `AlreadySolvedArtist`) with zero cooldown penalty.
2. **Brute-Force Cooldown:** Enforce a `1,000 ms` per-player cooldown between incorrect guesses (neither Title nor Artist matches); return `GuessRejected(roundId, reason, cooldownMs)` to the caller only. While `Paused`, guesses are rejected (`RoomPaused`).
3. **Normalization:** Lowercase input, strip diacritics (`FormD`), strip punctuation (`'`, `.`, `!`, `?`, `-`, `&`, `,`, `:`, `$`), and collapse whitespace. Compare against both the space-collapsed and space-stripped forms of `target` and `targetWithoutLeadingThe` (and for `Artist`, also individually credited featured/comma-separated artists).
4. **Damerau-Levenshtein Acceptance Thresholds:**
   * Normalized target length `<= 4` characters: **exact match** (`distance == 0`)
   * Normalized target length `5–9` characters: `distance <= 1`
   * Normalized target length `>= 10` characters: `distance <= 2`

### FR-6: Server-Side Authoritative Decay Scoring
1. Default round duration: `60,000 ms` (1 minute, configurable per track/round) starting from `startOffsetMs = 0`.
2. Score pool: `500` points maximum, `75` points minimum per part (`Title` and `Artist`, for `1,000` points maximum / `150` minimum combined per round), with `effectiveElapsedMs` clamped to `[0, durationMs]`:
   $$\text{PartPoints} = \max\left(75, \left\lfloor 500 - \left(\frac{\text{clampedElapsedMs}}{\text{durationMs}} \times 425\right) \right\rfloor\right)$$
3. Successful part guesses return `GuessAccepted(roundId, target, pointsAwarded, totalScore, rankInRound, fullySolved)` to the caller and `PlayerSolvedNotification` to the Host.

### FR-7: Round Completion, Round Summary & Final Game Summary Screens
1. A round completes when `effectiveElapsedMs >= roundDurationMs` **OR** `ActivePlayers.Count > 0 && ActivePlayers.All(p => SolvedTitlePlayers.Contains(p) && SolvedArtistPlayers.Contains(p))` (so 0-player rooms, disconnected solvers, or players who have only solved one of the two parts never end an active round prematurely).
2. **Between-Round Summary Screen (`RoundSummary`):** On round completion, `RoundEnded(roundId, title, artist, albumArtUrl, leaderboard)` (capped to Top 15) is broadcast to Host and Players, and round results are persisted asynchronously to PostgreSQL. Both views display the unedited `DisplayTitle`, `DisplayArtist`, and optional `AlbumArtUrl`; Players see their personal round outcome (solved/unsolved, `+points`, solve time, round rank) plus the Top 15 cumulative leaderboard (`+LastRoundPoints` + `TotalScore`), and the Host sees manual pacing controls (**Next Round** or **Finish Game**) plus an optional toggleable auto-advance timer (`SetAutoAdvance`, manual by default, `3,000–30,000 ms` summary window).
3. **Final Game Summary Screen (`Finished`):** When the Host triggers `FinishGame` (or the final round ends and Host advances), `GameEnded(totalRounds, finalLeaderboard)` is broadcast. Both views display a Top-3 podium + Final Top 15 standings; Players see a personal game recap (final rank, total score, rounds solved, average solve time) and Guest players see a **"Sign In & Claim These Stats"** CTA (`POST /api/profile/claim-guest`), while the Host sees a **"Play Again"** control.

### FR-8: Resilience, Reconnection & Host Recovery
1. Player scores and host privileges are **never** keyed to `Context.ConnectionId`. Secret `playerSessionId` (`>= 128`-bit CSPRNG UUIDv4) is never broadcast to other players; public leaderboards and solve notifications use a server-assigned public `playerId`.
2. On SignalR `onreconnected`, the browser automatically sends its same-origin `HttpOnly` auth cookie (`musically.auth`, when signed in) on the WebSocket handshake—with zero browser JWTs or `?access_token=` query strings—re-invokes `JoinRoomAsPlayer` or `JoinRoomAsHost`, and receives `FullStateSync` with the current mask, elapsed time, and score.
3. If the Host refreshes or loses tab `sessionStorage`, an authenticated Host matching `rooms.host_user_id` can recover their `hostToken` (`RecoverHostToken`), receive `FullStateSync` (`audioUrl` + `lastKnownAudioOffsetMs`), click **Resume Audio** to re-acquire browser playback activation, and invoke `ResumePlayback`.

### FR-9: Self-Hosted Logto OIDC BFF (`HttpOnly` Cookie), Profiles & Guest Claiming
1. **Guest-First Play:** Players can join any room and play full games without creating an account.
2. **Self-Hosted Logto OIDC BFF (`$0` MAU Fees via Standalone `Identity` Project):** Players and Hosts register/sign in via our shared standalone **Logto** SSO project on Railway (`Identity` / `TannerBrunscheon/Identity` — Email/Password, Google/Social OAuth, Passkeys/MFA, and Password Reset managed centrally in Logto Console). `Musically.API` acts as a server-side OIDC **Traditional Web** BFF (`AddOpenIdConnect` + `AddCookie`), issuing an encrypted `HttpOnly; SameSite=Lax` cookie (`musically.auth`) with zero auth SDK or JWTs in `Musically.Web`. `GET /api/auth/login` validates `returnUrl` as local-only (`StartsWith('/') && !StartsWith("//")`) to prevent Open Redirects.
3. **Profile Sync & Stats:** During OIDC token validation (`OnTokenValidated`), `Musically.API` upserts `users` (`logto_subject`, `email`, `display_name`, `avatar_url`) from Logto `/oidc/me` userinfo. Signed-in players accumulate lifetime stats (games played, rounds solved, total points, average solve time).
4. **Guest Session Claiming:** When a guest player signs in or registers during or after a game, they can invoke rate-limited `POST /api/profile/claim-guest` with their UUIDv4 `playerSessionId` to link unclaimed (`user_id IS NULL`) `room_players` and `round_results` rows (and update active in-memory `RoomRuntimeState`) to their profile.
5. **Host & Admin Gate:** Creating and controlling rooms requires an authenticated BFF cookie session; managing or listing tracks (`/api/tracks`) requires `is_admin = true`. Initial admin bootstrap (`Auth__BootstrapAdminEmail`) promotes the matching user **only** when Logto `/oidc/me` confirms `email_verified = true` **and** `NOT EXISTS (SELECT 1 FROM users WHERE is_admin = true)` (or via manual SQL).

### FR-10: Pluggable Music Providers (Default Demo Seeds + Native Spotify Premium)
1. **Default Built-In Demo Seeds (`local`):** Ship a royalty-free/public-domain MP3 seed pack served via `/media/{trackId}` (`EnableRangeProcessing: true`) so local Docker Compose and fresh Railway deploys work out of the box with zero external music accounts.
2. **Native Spotify Premium Host Support (`spotify`):** Authenticated Hosts with Spotify Premium can link their Spotify account (`user_music_connections`), browse/select their Spotify playlists when creating a room, and stream full tracks at any `startOffsetMs` via the **Spotify Web Playback SDK** in a desktop browser (EME/DRM required). Players never need Spotify accounts or SDKs and can still join from any mobile/desktop browser.
3. **Pluggable Provider Seam:** Isolate track resolution (`IMusicProvider` in `Musically.API`) and Host playback (`IHostAudioPlayer` in `Musically.Web`) so additional providers (`apple_music`, `itunes`, `deezer`, `r2`, `local_folder`) drop in without changing `GameHub`, `RoomTickHostedService`, scoring, or Player views.

---

## 4. Non-Functional Requirements

| ID | Requirement | Target / Constraint |
| :--- | :--- | :--- |
| **NFR-1** | **Concurrency & Scale** | Support at least **20 concurrent active rooms** with **50–100 players per room** (`1,000–2,000` concurrent WebSocket connections) on a single `.NET 11` API instance in v1. |
| **NFR-2** | **Guess Latency & Stability** | Sub-100ms p95 guess evaluation under burst load (e.g., 100 players guessing within 2 seconds in a room) with zero UI freezes or thread-pool starvation. |
| **NFR-3** | **Hot-Path Isolation** | Zero synchronous database I/O during active round ticks or `SubmitGuess`. |
| **NFR-4** | **SignalR Payload Ceiling** | Per-tick (`RevealCharacters`) and per-guess group broadcasts **must remain under 1 KB**; capped Top-15 `RoundEnded` and `RoomRosterUpdated` broadcasts stay **under 4 KB** (safely below PostgreSQL `NOTIFY`'s 8,000-byte limit). |
| **NFR-5** | **Crash Recovery & Multi-Replica Path** | **v1** runs `numReplicas = 1` active API replica with `< 5 s` crash/deploy state reconstruction from Postgres `rounds`. Scaling to `numReplicas > 1` in **v2** requires adding an owner-forwarding RPC layer so non-owning replicas route client Hub mutations to the room's owning replica. |
| **NFR-6** | **Transport Pinning** | Clients pin SignalR to WebSockets (`skipNegotiation: true`, `HttpTransportType.WebSockets`) to avoid sticky-session negotiation failures across Railway's proxy. |
| **NFR-7** | **Mobile Browser Support** | Responsive mobile-first Player UI (iOS Safari, Android Chrome) and explicit user-gesture audio unlock/resume on the Host view. |

---

## 5. Open Questions & Design Decisions for Review

Please review these items before we start Milestone 1 (`Card 002`):

| # | Decision Topic | Spec Gap / Tradeoff | Recommended Default |
| :--- | :--- | :--- | :--- |
| **1** | **Frontend Stack** | Spec defines SignalR JS client behavior but leaves UI framework open. | **Vue 3 + TypeScript + Vite + Pinia + Bootstrap 5 + Caddy 2** (consistent with `TeeTimeTally` and already scaffolded in `Musically.Web/`). |
| **2** | **Host & Player Authentication** | **RESOLVED:** Use **shared self-hosted Logto SSO (`Identity` Railway project / `TannerBrunscheon/Identity`) via `.NET 11` OIDC BFF (`HttpOnly` Cookie)** with **guest-first Player play + optional Profile Sign-In** (including guest session claiming), while **Host room control and Admin track management require Logto sign-in**. | Resolved |
| **3** | **Heartbeat vs. Disconnect Pause Timing** | **RESOLVED:** Spec §5.1 (5s heartbeat) conflicted with §9 (3s pause timeout). | Host sends `SyncPlaybackTime` every **2,000 ms**; server pauses after **> 6,000 ms** without heartbeat OR a **3,000 ms** grace timer after Host `OnDisconnectedAsync`. |
| **4** | **Game Length & Track Selection** | Spec includes `roundNumber` and `totalRounds` in `RoundStarted`, but does not specify how tracks are chosen or how many rounds a room plays. | Default to **10 rounds per room** (configurable `5–20` via `CreateRoom(hostName, totalRounds)`), randomly selecting non-repeating active tracks per room. |
| **5** | **Music Catalog & Media Delivery** | **RESOLVED:** Ship built-in royalty-free demo seeds (`local` via `/media/*`) plus native **Spotify Premium** (`spotify` via Web Playback SDK & Host playlist picker) behind pluggable `IMusicProvider` / `IHostAudioPlayer` adapters so future providers (`apple_music`, `itunes`, `deezer`, `r2`) drop in cleanly. | Resolved |
| **6** | **Late Joiners & Room Capacity** | Spec does not state whether players can join mid-round or if a room has a hard cap. | Allow **mid-round joins** (player receives current mask via `FullStateSync` and can solve remaining time); cap rooms at **100 active players** (configurable). |
