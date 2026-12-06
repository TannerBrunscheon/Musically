# Card 015: Game -> Rounds -> Songs Hierarchy & Dual Bottom-Up Chunked Scoreboards

- **Status:** `todo`
- **Depends On:** `012`, `014`

## Goal
Split Musically's single-level round model into a proper **Game -> Rounds -> Songs** structure and introduce dramatic post-song, post-round, and end-of-game dual leaderboards where standing tables reveal **the full player roster from the bottom up in groups of 5, finishing with the top 5 one by one**.

## Scope

1. **Three-Tier Game Hierarchy (`Game -> Rounds -> Songs`) & Per-Round Playlists:**
   - **Domain & Persistence (`Musically.API` + `Musically.Database`):**
     - Replace the 1-tier `TotalRounds` (`1 round == 1 song`) model with:
       - **Game:** Configured `TotalRounds` (e.g., 2–5 rounds per game), default `SongsPerRound` (e.g., 3–10 songs per round), and **Scoring Mode (`Absolute` default vs `Relative` normalized, configured via `Card 017`)**.
       - **Round (Independent Playlist per Round):** Each Round can bind to its **own music source / playlist** (`providerType`, `externalPlaylistId`, optional round title/playlist display name — e.g. Round 1: *90s Hits*, Round 2: *Disney Favorites*, Round 3: *Demo Pack*) rather than sharing one single playlist for the entire game. A Round groups its queued songs (`SongsPerRound`, dynamically bumped if the host adds songs mid-round) and accumulates each player's **Round Score** (`sum(song points in current round)` + any host Round score adjustments).
       - **Song:** Individual 60s playback/guess challenge within a Round with its own **Song Score** and `round_solves` persistence (`V5__rounds_and_songs_hierarchy.sql` storing per-round music source/playlist config, room `scoring_mode`, plus `song_number` / `song_scores` / `round_scores` cleanly alongside existing `rounds` / `round_solves`).
     - **Score Rollup (`Songs -> Rounds -> Game`):** Song scores always sum directly into the Round score; Round scores roll up into Overall Game score either directly (`Absolute`, default) or **normalized against the Round Winner (`Relative`: round winner(s) = `1,000` Game pts, others scaled as `Math.Round(playerRoundScore / maxRoundScore * 1000)`, or `0` if top score `<= 0`)**.
     - **Short Playlist Handling:** If a Round's selected playlist has fewer unique tracks than configured `SongsPerRound`, automatically cap that Round to the available track count cleanly (without duplicating tracks) and note the cap in Round Options.
     - Extend `RoomStatus` & hub contracts (`GameContracts.cs`, `RoomEngineService.cs`, `RoomRuntimeState.cs`) so state transitions distinguish:
       - **Song Completed (more songs remain in current round)** -> enters `SongSummary`.
       - **Round Completed (last song of a round ended, more rounds remain in game)** -> enters `RoundSummary`.
       - **Game Completed (last song of final round ended)** -> enters `Finished`.
     - Ensure `StartNextSong` / `StartNextRound`, auto-advance timers, and post-refresh/crash recovery (`RoomStateStore` + `FullStateSync`) preserve exact `(roundNumber, songNumber, songScores, roundScores, gameScores)`.

2. **Full Bottom-Up Chunked Scoreboard Reveal (`ChunkedLeaderboardReveal.vue` on Stage vs Immediate on Player):**
   - Return the **full sorted scoreboard** for the summary screens (no 15-player cap) via SignalR / snapshot payload (respecting chunked/compact DTO serialization so even 100+ players stay lightweight).
   - **Host Stage / Leaderboard Screen (No Autoloop):** Animate the standings reveal from **last place up** (~`1.5s` pacing per step, holding auto-advance until reveal completes):
     - Divide ranks `#6..#N` from the bottom into **groups of 5** aligned from `#6` downward so the **first (bottom-most) chunk** takes any remainder (< 5) rather than the `#6` chunk (e.g., for 23 players: `#23–#21`, `#20–#16`, `#15–#11`, `#10–#6`), revealing one chunk at a time upward.
     - Reveal the **final top 5 one by one** (`#5` -> `#4` -> `#3` -> `#2` -> `#1`), then **hold on the completed standings without autolooping** back around.
     - Provide Host Admin pacing / `"Reveal All"` skip control cleanly, and keep the finished song's audio playing cleanly in the background through the summary scoreboard reveal until the next song starts.
   - **Player Phones (`PlayerView.vue`):** Display updated Song / Round / Game placement & points **immediately** (no chunked animation delay on players' phones).

3. **Two Separate Leaderboards at Every Summary Stage:**
   - **When a Song ends (does NOT end the Round):**
     - **Leaderboard A — Song Results:** Scoreboard for the just-completed song (clearly highlighting the **Song Winner**).
     - **Leaderboard B — Current Round Standings:** Full **Round** scoreboard revealed bottom-up in chunks of 5 + last 5 one-by-one (clearly highlighting **who is currently winning the round**).
   - **When a Round ends (does NOT end the Game):**
     - **Leaderboard A — Completed Round Results:** Final scoreboard for the round just played (highlighting **who won the round**).
     - **Leaderboard B — Overall Game Standings:** Full cumulative **Game** scoreboard revealed bottom-up in chunks of 5 + last 5 one-by-one (highlighting **who is currently winning the game**).
   - **When the Game ends (Final Round completed):**
     - **Leaderboard A — Final Round Results:** Winner/scores for the final round just played.
     - **Leaderboard B — Final Overall Game Standings:** Full cumulative **Game** scoreboard revealed bottom-up in chunks of 5 + last 5 one-by-one (crowning **who won the game**).
   - Update `Musically.Web` (`HostView.vue`, `PlayerView.vue`, `HostSetup`) and `Musically.LoadTest` (`SignalRSwarmRunner` + `DemoGameRunner`) to match the updated contracts cleanly.

## Acceptance Criteria
- [ ] Host setup lets the host configure **Rounds per Game**, **Songs per Round**, and assign a **different playlist per Round** (Demo Pack or distinct Spotify playlists), and playback advances Song -> Round -> Game cleanly.
- [ ] Ending a non-final song shows both **Song Scoreboard (Song Winner)** and **Current Round Standings** (full list revealed bottom-up in chunks of 5, top 5 one-by-one).
- [ ] Ending a non-final round shows both **Round Scoreboard (Round Winner)** and **Overall Game Standings** (chunked bottom-up + top 5 one-by-one).
- [ ] Ending the final round shows both **Final Round Scoreboard** and **Final Game Winner Standings** (chunked bottom-up + top 5 one-by-one).
- [ ] DB persistence & crash recovery tests verify Song, Round, and Game score parity with zero drift.
