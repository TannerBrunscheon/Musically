# Card 016: Separate Host Admin Console, Live Moderation & Upcoming Song Queue Editor

- **Status:** `todo`
- **Depends On:** `005`, `014`, `015`

## Goal
Make the base host route a private **Host Admin Console webpage** and provide an openable big-screen **Stage / Leaderboard & Letter-Game Display webpage** for a TV/projector, so the host can manage the room privately without exposing spoilers, queue edits, or moderation tools on the shared display.

## Scope

1. **Base Admin Page + Tokenized Read-Only Stage Display (`Musically.Web` — `router/index.ts`):**
   - **Base Host Admin Console (`/host/:roomCode?`):**
     - The primary host workspace opened at `/host` (create/configure room, then transition directly into the private Host Admin view for that room).
     - **Audio Playback & Speaker Selector:** Music audio playback runs on `/host` Admin by default, with a **Speaker / Output Selector** control (using browser `HTMLMediaElement.setSinkId` hardware device selection on supported Chromium browsers for HTML5 audio, displaying `"Managed by OS"` where unsupported such as Safari/Firefox or Spotify Web Playback SDK; keep Spotify playback on Host OS audio without extra Spotify Connect device transfers, plus a simple Host-vs-Stage audio routing option so opening both tabs never double-plays).
     - **Openable Read-Only Stage URL (`/stage/:roomCode?dt=<displayToken>`):** Generates a scoped random **Display Token** (`DisplayTokenHash` stored on room & persisted in Postgres) with one-click **"Open Stage Display"**, **"Copy Stage Link"**, and **"Regenerate Display Link"** (rotating `DisplayTokenHash` to disconnect/revoke an old display session cleanly without ending the game) so any logged-out TV/projector browser can open the presentation screen without host privileges.
     - **Live Song Monitor & Transport Controls:** Displays the currently playing song's actual title, artist, album art, elapsed/remaining time, buffer/play/pause state, and host actions (`Pause`/`Resume`, `Skip`/`Start Next Song`, `Finish Game`).
     - **Round Options Drawer/Section (`Card 017`):** Embeds live-editable Round Options (auto-advance, upcoming round playlists/counts) alongside greyed-out locked game options (e.g. `Absolute` vs `Relative` once started).
   - **Openable Read-Only Stage / Leaderboard & Letter-Game Display (`/stage/:roomCode?dt=<displayToken>`):**
     - Strictly **read-only** big-screen presentation page designed to stay open on any TV/projector (authorized by room code + display token via dedicated `DisplayGroup`, with zero host/admin mutations and zero upcoming-track spoilers):
       - **Before the Game Starts (Lobby):** Prominently displays the **Room Code**, scannable **QR Code** for players to join, and the **auto-scrolling paginated all-players roster** (`Card 014`).
       - **During Active Play:** Displays the **Letter Reveal Game Board** (Song Title + Artist masks and countdown timer, with no standings or solve feed).
       - **Between Songs / Rounds / End of Game:** Displays track answer reveal + album art + **Dual Bottom-Up Chunked Scoreboards** (`Card 015`).

2. **Upcoming Song Queue Viewer, Per-Round Playlists, Search, Swap & Drag Reorder:**
   - **Host-Only Upcoming Queue & Per-Round Playlist Access (`Musically.API`):**
     - Track `QueuedTracks` and `AvailablePlaylistTracks` **per Round** (since each Round can use a different playlist!) in `RoomRuntimeState` and persist queue & playlist bindings in `RoomStateStore` for crash/refresh recovery (supporting Demo Pack, full paginated `/v1/me/playlists` beyond 50 playlists, and full paginated Spotify playlist tracks).
     - Never broadcast upcoming tracks to `PlayersGroup` or the unauthenticated Stage leaderboard payload.
   - **Queue Editing (`GameHub` host-authorized methods + `HostAdminView.vue`):**
     - View all upcoming queued songs grouped by **Round** (showing each Round's assigned playlist name, with support to change an unstarted Round's playlist cleanly).
     - **Click-and-Drag Reorder:** Smooth click-and-drag reordering across unlocked upcoming songs (within or across unstarted rounds, plus accessible up/down fallback buttons) synced authoritatively via `ReorderUpcomingQueue`.
     - **Swap Track:** Pick any upcoming slot and replace it with a different song from that round's playlist (`ReplaceQueuedTrack`).
     - **Search & Add from Playlist (Bumps Round Song Count):** Live search by title or artist across that round's selected playlist (or any connected playlist) to add/insert tracks into the upcoming lineup (`AddTrackToQueue`), incrementing `SongsPerRound` for that Round cleanly (`+1` song).
     - Lock already-played and currently-playing slots so playback never desyncs.

3. **Full Player Roster, Score Adjustment & Kick Moderation:**
   - **All-Players Roster & Live Scores:** Searchable/paginated list of every player in the room showing current **Song**, **Round**, and **Overall Game** scores, connection state, and solve status.
   - **Arbitrary Score Adjustment (`+` / `-` points at Round Level):**
     - Let the host add or subtract arbitrary points for any player (`AdjustPlayerScore(roomCode, hostToken, playerSessionId, roundNumber, deltaPoints, reason?)`) on `GameHub`.
     - Adjustments apply directly to that player's **Round Score** and automatically roll up into the **Overall Game Score** according to the room's `Absolute` vs `Relative` setting (`Card 017`).
     - Persist adjustments cleanly to PostgreSQL (so score parity & crash recovery remain exact) and immediately broadcast updated standings to all screens.
   - **Kick Player:**
     - Let the host kick a disruptive/duplicate player (`KickPlayer(roomCode, hostToken, playerSessionId)`), evicting their connection, recording `playerSessionId` in a per-room `KickedPlayerSessionIds` blocklist so page refresh / auto-reconnect cannot silently rejoin (notifying `"Removed from room"`), and updating roster counts + leaderboards in real time.

## Acceptance Criteria
- [ ] Opening `/host` / `/host/:roomCode` lands on the private Host Admin Console, with a one-click action to open the separate Stage / Leaderboard / Letter-Game webpage on a TV/projector.
- [ ] Before the game starts, the openable Stage / Leaderboard webpage displays the Room Code, QR Code for joining, and all joined players cleanly without spoilers or admin controls.
- [ ] Host Admin monitors current song/playback, views every player & score, adds/subtracts scores arbitrarily, and kicks players cleanly in real time.
- [ ] Host sees upcoming queued songs, click-drags to reorder them, swaps queued tracks, and searches the selected playlist to add/insert songs.
- [ ] Players never receive upcoming song details or access host moderation/queue endpoints; backend authorization tests verify `[Authorize]` + `VerifyHostCredentials`.
- [ ] Unit tests, Postgres persistence/crash-recovery checks, and Vue component/view tests pass cleanly.
