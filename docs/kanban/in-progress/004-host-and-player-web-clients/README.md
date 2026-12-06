# Card 004 — Host & Player Web Clients (Milestone 3)

- **Status:** `in-progress`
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
   * Implement pluggable `IHostAudioPlayer` (`Html5AudioPlayer` for `local`/HTTP tracks + `SpotifyWebPlaybackPlayer` for `spotify` tracks with desktop DRM check, `player_state_changed` active-position `ConfirmPlaybackStarted` trigger, `position - startOffsetMs` round-relative heartbeat normalization, continuing playback through `RoundSummary` with a quick clean fade-out into the next track's `LoadTrack`/`Buffering` and stopping cleanly on `GameEnded`).
   * Explicit **"Enable Audio / Start"** user gesture to unlock browser autoplay policies, plus a **"Click to Resume Audio"** prompt on hard refresh (`RecoverHostToken` + `ResumePlayback` seeking to `HostLastKnownAudioOffsetMs`).
   * Drive `ConfirmPlaybackStarted` on active playback, send `SyncPlaybackTime` heartbeats every `2,000 ms`, render a real-time solve feed (`PlayerSolvedNotification`), and provide Host **Round Summary (`RoundSummary`)** controls (**Next Round** / **Finish Game** plus toggleable auto-advance via `SetAutoAdvance`, manual by default, optional countdown + skip/Next Round toggle) and **Final Game Summary (`Finished`)** **Play Again** control.
3. **Player Screen, Summary Screens & Profile (`PlayerView.vue`, `ProfileView.vue`):**
   * **Guest-first join flow:** Enter `roomCode` + `displayName` immediately with zero sign-up wall, plus optional **"Sign in with Logto to Save Stats"** button.
   * Masked Wheel-of-Fortune board applying `RevealCharacters` deltas (`{ index, char }`), plus `RoundPaused` / `RoundResumed` pause banner.
   * Guess input with `1,000 ms` visual cooldown indicator and personal score/rank feedback (`GuessAccepted`).
   * **Between-Round Summary Screen (`RoundSummary`):** Displays unedited song title, artist, album art, personal round outcome (`+points`, solve time, rank), and Top 15 cumulative standings.
   * **Final Game Summary Screen (`Finished`):** Displays Top-3 podium, Final Top 15 standings, personal game recap (final rank, total score, rounds solved, average solve time), and a Guest **"Sign In & Claim These Stats"** CTA.
   * **Profile & Claim Guest Stats:** `ProfileView.vue` showing lifetime games played, rounds solved, total points, and a 1-tap **"Claim Guest Game History"** action (`POST /api/profile/claim-guest`).

## Acceptance Criteria

- [x] `npm --prefix Musically.Web run lint:oxlint` and `npm --prefix Musically.Web run build` pass with 0 errors/warnings.
- [ ] Guests can join and play a full round without logging in; signing in via Logto BFF links lifetime stats and unlocks Host room creation.
- [ ] Full round lifecycle (including pause/resume & Host refresh recovery) works locally via Caddy (`:8080`) on `/hubs/game` WebSockets.
- [ ] Hard-refreshing Host or Player mid-round restores state seamlessly via `FullStateSync`.
