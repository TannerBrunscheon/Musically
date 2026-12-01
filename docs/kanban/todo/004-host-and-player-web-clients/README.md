# Card 004 — Host & Player Web Clients (Milestone 3)

- **Status:** `todo`
- **Depends On:** `003`, `005`

## Goal

Build the responsive Vue 3 Host and Player experiences over SignalR WebSockets (`skipNegotiation: true`).

## Scope

1. **SignalR Client Infrastructure (`Musically.Web/src/services/signalr.ts`):**
   * Pin `skipNegotiation: true` and `HttpTransportType.WebSockets` with automatic reconnect.
   * Re-invoke `JoinRoomAsHost` / `JoinRoomAsPlayer` on `onreconnected` to trigger `FullStateSync`.
   * Persist `playerSessionId` in `localStorage` and `hostToken` in `sessionStorage`.
2. **Host Screen (`HostView.vue`):**
   * Create/rejoin room, display join code & QR/link, live active player count & top leaderboard.
   * Explicit **"Enable Audio / Start"** user gesture to unlock browser autoplay policies.
   * HTML5 `<audio>` player reacting to `LoadTrack`, hooking `playing` event -> `ConfirmPlaybackStarted`, sending periodic `SyncPlaybackTime` heartbeats, and rendering a real-time solve feed (`PlayerSolvedNotification`).
   * Resume/seek to `HostLastKnownAudioOffsetMs` on Host refresh/reconnect.
3. **Player Screen (`PlayerView.vue`):**
   * Mobile-first join flow (`roomCode` + `displayName`).
   * Masked Wheel-of-Fortune board applying `RevealCharacters` deltas (`{ index, char }`).
   * Guess input with `1,000 ms` visual cooldown indicator, personal score/rank feedback (`GuessAccepted`), and round summary leaderboard (`RoundEnded`).

## Acceptance Criteria

- [ ] `npm --prefix Musically.Web run lint:oxlint` and `npm --prefix Musically.Web run build` pass with 0 errors/warnings.
- [ ] Full round lifecycle works locally via Caddy (`:8080`) on `/hubs/game` WebSockets.
- [ ] Hard-refreshing Host or Player mid-round restores state seamlessly via `FullStateSync`.
