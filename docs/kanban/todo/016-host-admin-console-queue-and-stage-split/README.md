# Card 016: Separate Host Admin Console, Live Moderation & Upcoming Song Queue Editor

- **Status:** `todo`
- **Depends On:** `005`, `014`, `015`

## Goal
Separate the **public projector/TV Stage & Leaderboard webpage** from a private **Host Admin Console webpage** so the host can manage a live game from their own device without exposing spoilers, queue edits, or moderation tools on the shared leaderboard screen.

## Scope

1. **Two Separate Host Webpages (`Musically.Web` — `router/index.ts`):**
   - **Stage / Leaderboard Display Webpage (`/host/:roomCode?` or `/host/:roomCode/display`):**
     - Dedicated big-screen presentation view (for TV/projector): Pre-round paginated lobby + QR code, Reveal-only board during live playback, and the Dual Bottom-Up Chunked Scoreboards (`Card 015`) plus speaker audio playback.
     - Contains no upcoming song spoilers or admin/moderation buttons on the shared screen, with a clean link/QR button for the host to launch the Admin Console in another tab/device.
   - **Host Admin Console Webpage (`/host/:roomCode/admin`):**
     - Host-authenticated control dashboard (resolving credentials via `musically.auth` + `RecoverHostToken` so the host can open it on a second monitor, laptop, or phone alongside the Stage Display).
     - **Live Song Monitor & Transport Controls:** Displays the currently playing song's actual title, artist, album art, elapsed/remaining time, active buffer/play/pause state, and host actions (`Pause`/`Resume`, `Skip`/`Start Next Song`, `Finish Game`).

2. **Upcoming Song Queue Viewer, Search, Swap & Drag Reorder:**
   - **Host-Only Upcoming Queue & Full Playlist Access (`Musically.API`):**
     - Track `QueuedTracks` and `AvailablePlaylistTracks` in `RoomRuntimeState` and persist queue state in `RoomStateStore` for crash/refresh recovery (supporting both Demo Pack and full paginated Spotify playlist tracks).
     - Never broadcast upcoming tracks to `PlayersGroup` or the unauthenticated Stage leaderboard payload.
   - **Queue Editing (`GameHub` host-authorized methods + `HostAdminView.vue`):**
     - View all upcoming queued songs labeled by Round/Song slot.
     - **Click-and-Drag Reorder:** Smooth click-and-drag reordering across unlocked upcoming songs (with accessible up/down fallback buttons) synced authoritatively via `ReorderUpcomingQueue`.
     - **Swap Track:** Pick any upcoming slot and replace it with a different song from the selected playlist (`ReplaceQueuedTrack`).
     - **Search & Add from Playlist:** Live search by title or artist across the room's selected playlist to add/insert tracks into the upcoming lineup (`AddTrackToQueue`).
     - Lock already-played and currently-playing slots so playback never desyncs.

3. **Full Player Roster, Score Adjustment & Kick Moderation:**
   - **All-Players Roster & Live Scores:** Searchable/paginated list of every player in the room showing current **Song**, **Round**, and **Overall Game** scores, connection state, and solve status.
   - **Arbitrary Score Adjustment (`+` / `-` points):**
     - Let the host add or subtract arbitrary points for any player (`AdjustPlayerScore(roomCode, hostToken, playerSessionId, deltaPoints, scope, reason?)`) on `GameHub`.
     - Persist adjustments cleanly to PostgreSQL (so score parity & crash recovery remain exact) and immediately broadcast updated standings to all screens.
   - **Kick Player:**
     - Let the host kick a disruptive/duplicate player (`KickPlayer(roomCode, hostToken, playerSessionId)`), evicting their connection, removing/blocking their active session from the room, and updating roster counts + leaderboards in real time.

## Acceptance Criteria
- [ ] Host can run the public Stage / Leaderboard webpage on a shared TV/projector while operating the separate Host Admin Console webpage privately on their own device.
- [ ] Host Admin monitors current song/playback, views every player & score, adds/subtracts scores arbitrarily, and kicks players cleanly in real time.
- [ ] Host sees upcoming queued songs, click-drags to reorder them, swaps queued tracks, and searches the selected playlist to add/insert songs.
- [ ] Players never receive upcoming song details or access host moderation/queue endpoints; backend authorization tests verify `[Authorize]` + `VerifyHostCredentials`.
- [ ] Unit tests, Postgres persistence/crash-recovery checks, and Vue component/view tests pass cleanly.
