# Card 015: Game -> Rounds -> Songs Hierarchy & Dual Bottom-Up Chunked Scoreboards

- **Status:** `todo`
- **Depends On:** `012`, `014`

## Goal
Split Musically's single-level round model into a proper **Game -> Rounds -> Songs** structure and introduce dramatic post-song, post-round, and end-of-game dual leaderboards where standing tables reveal **the full player roster from the bottom up in groups of 5, finishing with the top 5 one by one**.

## Scope

1. **Three-Tier Game Hierarchy (`Game -> Rounds -> Songs`):**
   - **Domain & Persistence (`Musically.API` + `Musically.Database`):**
     - Replace the 1-tier `TotalRounds` (`1 round == 1 song`) model with:
       - **Game:** Configured `TotalRounds` (e.g., 2–5 rounds per game) and `SongsPerRound` (e.g., 3–10 songs per round), selecting `TotalRounds * SongsPerRound` tracks total.
       - **Round:** A grouping of `SongsPerRound` songs; accumulates each player's **Round Score** (`sum(song points in current round)`).
       - **Song:** Individual 60s playback/guess challenge with its own **Song Score** and `round_solves` persistence (`V5__rounds_and_songs_hierarchy.sql` adding `song_number` / `song_scores` / `round_scores` cleanly alongside existing `rounds` / `round_solves`).
     - Extend `RoomStatus` & hub contracts (`GameContracts.cs`, `RoomEngineService.cs`, `RoomRuntimeState.cs`) so state transitions distinguish:
       - **Song Completed (more songs remain in current round)** -> enters `SongSummary`.
       - **Round Completed (last song of a round ended, more rounds remain in game)** -> enters `RoundSummary`.
       - **Game Completed (last song of final round ended)** -> enters `Finished`.
     - Ensure `StartNextSong` / `StartNextRound`, auto-advance timers, and post-refresh/crash recovery (`RoomStateStore` + `FullStateSync`) preserve exact `(roundNumber, songNumber, songScores, roundScores, gameScores)`.

2. **Full Bottom-Up Chunked Scoreboard Reveal (`ChunkedLeaderboardReveal.vue`):**
   - Return the **full sorted scoreboard** for the summary screens (no 15-player cap) via SignalR / snapshot payload (respecting chunked/compact DTO serialization so even 100+ players stay lightweight).
   - Animate the standings reveal from **last place up**:
     - Divide ranks `#6..#N` from the bottom into **groups of 5** (e.g., for 23 players: `#23–#19`, `#18–#14`, `#13–#9`, `#8–#6`), revealing one chunk at a time upward.
     - Reveal the **final top 5 one by one** (`#5` -> `#4` -> `#3` -> `#2` -> `#1`).
     - Provide Host pacing / `"Reveal All"` skip button so a host can speed up or inspect cleanly.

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
- [ ] Host setup lets the host configure both **Rounds per Game** and **Songs per Round**, and playback advances Song -> Round -> Game cleanly.
- [ ] Ending a non-final song shows both **Song Scoreboard (Song Winner)** and **Current Round Standings** (full list revealed bottom-up in chunks of 5, top 5 one-by-one).
- [ ] Ending a non-final round shows both **Round Scoreboard (Round Winner)** and **Overall Game Standings** (chunked bottom-up + top 5 one-by-one).
- [ ] Ending the final round shows both **Final Round Scoreboard** and **Final Game Winner Standings** (chunked bottom-up + top 5 one-by-one).
- [ ] DB persistence & crash recovery tests verify Song, Round, and Game score parity with zero drift.
