# Card 016: Separate Host Admin Console, Live Moderation & Upcoming Song Queue Editor

- **Status:** `todo`
- **Depends On:** `005`, `014`, `015`

## Goal
Make the base host route a private **Host Admin Console webpage** and provide an openable big-screen **Stage / Leaderboard & Letter-Game Display webpage** for a TV/projector, so the host can manage the room privately without exposing spoilers, queue edits, or moderation tools on the shared display.

## Scope

1. **Base Admin Page + Openable Stage / Leaderboard Display (`Musically.Web` — `router/index.ts`):**
   - **Base Host Admin Console (`/host/:roomCode?`):**
     - The primary host workspace opened at `/host` (create/configure room, then transition directly into the private Host Admin view for that room).
     - Includes a prominent **"Open Leaderboard / Stage Screen"** action (opens `/stage/:roomCode` or `/host/:roomCode/display` in a new tab/window or copyable TV link for a projector/second screen).
     - **Live Song Monitor & Transport Controls:** Displays the currently playing song's actual title, artist, album art, elapsed/remaining time, buffer/play/pause state, and host actions (`Pause`/`Resume`, `Skip`/`Start Next Song`, `Finish Game`).
   - **Openable Stage / Leaderboard & Letter-Game Display (`/stage/:roomCode` or `/host/:roomCode/display`):**
     - Clean big-screen presentation page designed to stay open on a TV/projector across the whole session (connected via SignalR with spoiler-free stage/host-display events—never showing upcoming songs or admin/moderation UI):
       - **Before the Game Starts (Lobby):** Prominently displays the **Room Code**, scannable **QR Code** for players to join, and the **auto-scrolling paginated all-players roster** (`Card 014`).
       - **During Active Play:** Displays the **Letter Reveal Game Board** (Song Title + Artist masks and countdown timer, with no standings or solve feed).
       - **Between Songs / Rounds / End of Game:** Displays track answer reveal + album art + **Dual Bottom-Up Chunked Scoreboards** (`Card 015`).

2. **Upcoming Song Queue Viewer, Per-Round Playlists, Search, Swap & Drag Reorder:**
   - **Host-Only Upcoming Queue & Per-Round Playlist Access (`Musically.API`):**
     - Track `QueuedTracks` and `AvailablePlaylistTracks` **per Round** (since each Round can use a different playlist!) in `RoomRuntimeState` and persist queue & playlist bindings in `RoomStateStore` for crash/refresh recovery (supporting both Demo Pack and full paginated Spotify playlist tracks).
     - Never broadcast upcoming tracks to `PlayersGroup` or the unauthenticated Stage leaderboard payload.
   - **Queue Editing (`GameHub` host-authorized methods + `HostAdminView.vue`):**
     - View all upcoming queued songs grouped by **Round** (showing each Round's assigned playlist name, with support to change an unstarted Round's playlist cleanly).
     - **Click-and-Drag Reorder:** Smooth click-and-drag reordering across unlocked upcoming songs (within or across unstarted rounds, plus accessible up/down fallback buttons) synced authoritatively via `ReorderUpcomingQueue`.
     - **Swap Track:** Pick any upcoming slot and replace it with a different song from that round's playlist (`ReplaceQueuedTrack`).
     - **Search & Add from Playlist:** Live search by title or artist across that round's selected playlist (or any connected playlist) to add/insert tracks into the upcoming lineup (`AddTrackToQueue`).
     - Lock already-played and currently-playing slots so playback never desyncs.

3. **Full Player Roster, Score Adjustment & Kick Moderation:**
   - **All-Players Roster & Live Scores:** Searchable/paginated list of every player in the room showing current **Song**, **Round**, and **Overall Game** scores, connection state, and solve status.
   - **Arbitrary Score Adjustment (`+` / `-` points):**
     - Let the host add or subtract arbitrary points for any player (`AdjustPlayerScore(roomCode, hostToken, playerSessionId, deltaPoints, scope, reason?)`) on `GameHub`.
     - Persist adjustments cleanly to PostgreSQL (so score parity & crash recovery remain exact) and immediately broadcast updated standings to all screens.
   - **Kick Player:**
     - Let the host kick a disruptive/duplicate player (`KickPlayer(roomCode, hostToken, playerSessionId)`), evicting their connection, removing/blocking their active session from the room, and updating roster counts + leaderboards in real time.

## Acceptance Criteria
- [ ] Opening `/host` / `/host/:roomCode` lands on the private Host Admin Console, with a one-click action to open the separate Stage / Leaderboard / Letter-Game webpage on a TV/projector.
- [ ] Before the game starts, the openable Stage / Leaderboard webpage displays the Room Code, QR Code for joining, and all joined players cleanly without spoilers or admin controls.
- [ ] Host Admin monitors current song/playback, views every player & score, adds/subtracts scores arbitrarily, and kicks players cleanly in real time.
- [ ] Host sees upcoming queued songs, click-drags to reorder them, swaps queued tracks, and searches the selected playlist to add/insert songs.
- [ ] Players never receive upcoming song details or access host moderation/queue endpoints; backend authorization tests verify `[Authorize]` + `VerifyHostCredentials`.
- [ ] Unit tests, Postgres persistence/crash-recovery checks, and Vue component/view tests pass cleanly.
