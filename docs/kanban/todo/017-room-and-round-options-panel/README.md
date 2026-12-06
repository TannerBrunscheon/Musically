# Card 017: Room & Round Options Panel (Host Setup & Live Admin Controls)

- **Status:** `todo`
- **Depends On:** `015`, `016`

## Goal
Consolidate game rules and live pacing settings into a clear **Room & Round Options** experience across both initial room setup and the live **Host Admin Console** (`/host/:roomCode`), clearly distinguishing immutable game rules (greyed out once started) from settings the host can adjust dynamically mid-game.

## Scope

1. **Scoring Mode (`Absolute` vs `Relative`, Default: `Absolute`):**
   - **Room-level rule (`CreateRoom` + persisted in `RoomRuntimeState` / DB):**
     - **`Absolute` (Default):** Song points add straight into Round scores, and Round scores add straight into Overall Game scores. Adding extra songs to a Round increases that Round's total point weight naturally.
     - **`Relative` (Normalized to Round Winner):** Each Round scales against the Round's top scorer (`winner(s) = 1,000` Game pts, others `Math.Round(playerRoundScore / topRoundScore * 1000)`, clamped cleanly at `0` / `0` when all scores are `0`), giving every Round equal weight even if `SongsPerRound` differs across rounds.
   - **Locked After Game Start:** Highlighted in the Admin Console **Round Options** panel as locked/greyed out once gameplay leaves `Lobby` so mid-game scoring formulas cannot silently shift retroactively.

2. **Live Editable Round & Pacing Options (Active / Not Greyed Out):**
   - **Move Auto-Advance Here:** Relocate the existing **Auto-Advance** toggle and summary duration selector cleanly into the unified **Round Options** panel (removing duplicate scattered toggles).
   - **End Song Early When All Players Solve:** Add a live-editable toggle (defaulting to enabled) controlling whether `HaveAllActivePlayersSolved()` finishes a song immediately or lets the 60s timer finish cleanly.
   - **Per-Round Playlist & Song Count Overrides:** Allow editing **Songs per Round** (or adding/removing queued songs) and changing the **Playlist** for any Round that has not yet started; automatically cap a Round's song count to the playlist's available unique track count (surfacing a clear note in Round Options when a playlist is shorter than `SongsPerRound`), and lock playlists/counts for already-completed or currently-active rounds.
   - **Stage Scoreboard Pacing:** Configure bottom-up reveal chunk cadence (chunks of 5 -> top 5 one by one) or skip/reveal-all behavior for the Stage Display (`Card 015`).

3. **Backend Authorization & State Sync (`Musically.API`):**
   - Expose typed Hub/REST validation in `RoomEngineService`:
     - Reject mutations to locked fields (`ScoringMode`, already-played round playlists/counts) with clear error feedback if invoked after start.
     - Broadcast live option updates to Host Admin and Stage Display (read-only) and persist in `RoomStateStore` so page refresh or API failover restores exact options.

## Acceptance Criteria
- [ ] Host Admin Console features a clean **Round Options** section housing Scoring Mode (`Absolute`/`Relative`), Auto-Advance, Summary Duration, and upcoming Round song-count/playlist controls.
- [ ] `Absolute` vs `Relative` defaults to `Absolute`, is configurable in Lobby, and renders visibly disabled/greyed out with a lock indicator once the game starts (enforced server-side as well).
- [ ] Editable options (Auto-Advance, upcoming Round song counts/playlists, scoreboard reveal pacing) remain active and apply cleanly mid-game.
- [ ] Unit tests verify lock enforcement, both scoring modes (`Absolute` and `Relative`), and Postgres persistence across room recovery.
