# Card 004 — Host & Player Web Clients (Milestone 3)

- **Status:** `todo`
- **Depends On:** `003`, `005`

## Goal

Build the responsive Vue 3 Host and Player experiences over SignalR WebSockets (`skipNegotiation: true`).

## Scope

1. **Auth Store & SignalR Client Infrastructure (`Musically.Web/src/`):**
   * Install `@microsoft/signalr`; build Pinia `useAuthStore` calling `/api/auth/{register,login,logout,me}` with `credentials: 'include'` and CSRF origin/header protection.
   * Pin SignalR to `skipNegotiation: true` + `HttpTransportType.WebSockets` (same-origin Caddy proxy sends the `HttpOnly` auth cookie automatically on WebSocket upgrades; restart `HubConnection` if the user signs in/out mid-session).
   * Re-invoke `JoinRoomAsHost` / `JoinRoomAsPlayer` on `onreconnected` to trigger `FullStateSync`.
   * Persist `playerSessionId` in `localStorage` and `hostToken` in `sessionStorage`.
2. **Host Screen (`HostView.vue`):**
   * Require self-hosted sign-in before creating/hosting a room (prompt Login/Register modal or redirect cleanly).
   * Create/rejoin room, display join code & QR/link, live active player count & top leaderboard.
   * Explicit **"Enable Audio / Start"** user gesture to unlock browser autoplay policies.
   * HTML5 `<audio>` player reacting to `LoadTrack`, hooking `playing` event -> `ConfirmPlaybackStarted`, sending periodic `SyncPlaybackTime` heartbeats, and rendering a real-time solve feed (`PlayerSolvedNotification`).
   * Resume/seek to `HostLastKnownAudioOffsetMs` on Host refresh/reconnect.
3. **Player Screen & Profile (`PlayerView.vue`, `LoginView.vue`, `ProfileView.vue`):**
   * **Guest-first join flow:** Enter `roomCode` + `displayName` immediately with zero sign-up wall, plus optional **"Sign in / Create Account to Save Stats"** UI (email/password, plus Google OAuth & Passkey triggers from Card `008`).
   * Masked Wheel-of-Fortune board applying `RevealCharacters` deltas (`{ index, char }`).
   * Guess input with `1,000 ms` visual cooldown indicator, personal score/rank feedback (`GuessAccepted`), and round summary leaderboard (`RoundEnded`).
   * **Profile & Claim Guest Stats:** `ProfileView.vue` showing lifetime games played, rounds solved, total points, a 1-tap **"Claim Guest Game History"** action (`POST /api/profile/claim-guest`), and Passkey management (Card `008`).

## Acceptance Criteria

- [ ] `npm --prefix Musically.Web run lint:oxlint` and `npm --prefix Musically.Web run build` pass with 0 errors/warnings.
- [ ] Guests can join and play a full round without logging in; signing in via self-hosted cookie auth links lifetime stats and unlocks Host room creation.
- [ ] Full round lifecycle works locally via Caddy (`:8080`) on `/hubs/game` WebSockets.
- [ ] Hard-refreshing Host or Player mid-round restores state seamlessly via `FullStateSync`.
