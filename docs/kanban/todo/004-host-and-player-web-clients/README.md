# Card 004 — Host & Player Web Clients (Milestone 3)

- **Status:** `todo`
- **Depends On:** `003`, `005`

## Goal

Build the responsive Vue 3 Host and Player experiences over SignalR WebSockets (`skipNegotiation: true`) with Logto OIDC BFF (`HttpOnly` cookie) sign-in and Guest-first play.

## Scope

1. **Auth Store & SignalR Client Infrastructure (`Musically.Web/src/`):**
   * Install `@microsoft/signalr`; build Pinia `useAuthStore` calling `GET /api/auth/me` and `POST /api/auth/logout` with `credentials: 'include'` + `X-Requested-With` CSRF header, and redirecting to `/api/auth/login?returnUrl=...` for Sign In (zero frontend auth SDK; Logto hosts Email/Password, OAuth, Passkeys, and Password Reset).
   * Pin SignalR to `skipNegotiation: true` + `HttpTransportType.WebSockets` (same-origin Caddy proxy sends the `HttpOnly` auth cookie automatically on WebSocket upgrades; restart `HubConnection` if the user signs out mid-session).
   * Re-invoke `JoinRoomAsHost` / `JoinRoomAsPlayer` on `onreconnected` to trigger `FullStateSync`.
   * Generate CSPRNG UUIDv4 `playerSessionId` in `localStorage` and store `hostToken` in `sessionStorage` (calling `RecoverHostToken` if `sessionStorage` was cleared).
2. **Host Screen (`HostView.vue`):**
   * Require Logto BFF sign-in before creating/hosting a room (redirect cleanly to `/api/auth/login?returnUrl=/host`).
   * Create/rejoin room (`totalRounds` configurable `5–20`, select `local` demo pack or connected `spotify` playlist), display join code & QR/link, live active player count & Top 15 leaderboard.
   * Implement pluggable `IHostAudioPlayer` (`Html5AudioPlayer` for `local`/HTTP tracks + `SpotifyWebPlaybackPlayer` for `spotify` tracks with desktop DRM check & Spotify Connect account status).
   * Explicit **"Enable Audio / Start"** user gesture to unlock browser autoplay policies, plus a **"Click to Resume Audio"** prompt on hard refresh (`RecoverHostToken` + `ResumePlayback` seeking to `HostLastKnownAudioOffsetMs`).
   * Drive `ConfirmPlaybackStarted` on active playback, send `SyncPlaybackTime` heartbeats every `2,000 ms`, and render a real-time solve feed (`PlayerSolvedNotification`).
3. **Player Screen & Profile (`PlayerView.vue`, `ProfileView.vue`):**
   * **Guest-first join flow:** Enter `roomCode` + `displayName` immediately with zero sign-up wall, plus optional **"Sign in with Logto to Save Stats"** button.
   * Masked Wheel-of-Fortune board applying `RevealCharacters` deltas (`{ index, char }`), plus `RoundPaused` / `RoundResumed` pause banner.
   * Guess input with `1,000 ms` visual cooldown indicator, personal score/rank feedback (`GuessAccepted`), and Top 15 round summary leaderboard (`RoundEnded`).
   * **Profile & Claim Guest Stats:** `ProfileView.vue` showing lifetime games played, rounds solved, total points, and a 1-tap **"Claim Guest Game History"** action (`POST /api/profile/claim-guest`).

## Acceptance Criteria

- [ ] `npm --prefix Musically.Web run lint:oxlint` and `npm --prefix Musically.Web run build` pass with 0 errors/warnings.
- [ ] Guests can join and play a full round without logging in; signing in via Logto BFF links lifetime stats and unlocks Host room creation.
- [ ] Full round lifecycle (including pause/resume & Host refresh recovery) works locally via Caddy (`:8080`) on `/hubs/game` WebSockets.
- [ ] Hard-refreshing Host or Player mid-round restores state seamlessly via `FullStateSync`.
