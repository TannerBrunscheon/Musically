# Card 003 — In-Memory Room Engine & String Matcher (Milestone 2)

- **Status:** `in-progress`
- **Depends On:** `002`

## Goal

Build the zero-sync-DB-I/O in-memory game engine, crash/restart recovery loop, gameplay algorithms, and asynchronous batch persistence pipeline.

## Scope

1. **Pure Gameplay Services (`Musically.API/Game/`):**
   * `TitleSanitizer`: Iteratively strip trailing parenthetical/bracketed tags and hyphenated suffixes matching `\b(remaster(?:ed|ing|s)?|radio edit|version|live|deluxe|bonus)\b` while preserving featured artist credits (`feat.`, `ft.`, `featuring`).
   * `RevealScheduleBuilder`: Immediate non-alphanumeric chars at `0 ms`, silence `0–4,000 ms`, weighted low-frequency-first reveals `4,000–24,000 ms` (~75% letters/digits `Q,Z,X,J,K,V,W,Y,0–9` before `E,T,A,O,I,N,S`, guarding 1–2 char titles), rapid completion `24,000–28,000 ms`.
   * `GuessMatcher`: Lowercase, diacritic stripping (`FormD`), punctuation removal (`'`, `.`, `!`, `?`, `-`, `&`, `,`, `:`, `$`), whitespace collapse, and Damerau-Levenshtein matching against both space-collapsed and space-stripped forms of `target` and `targetWithoutLeadingThe` using thresholds (`<=4: 0`, `5–9: <=1`, `>=10: <=2`).
   * `ScoreCalculator`: Clamp `effectiveElapsedMs` to `[0, durationMs]`, `max(150, floor(1000 - (clampedElapsedMs / durationMs) * 850))`.
2. **In-Memory Concurrency & Tick Loop:**
   * `RoomRuntimeState` with dedicated `SemaphoreSlim(1, 1)`, immutable round config, mutable round state (`RevealedIndices` deduping on backward drift, `PausedAtUtc`, `PausedDurationMs`), and `1,000 ms` wrong-guess cooldown tracking.
   * `RoomTickHostedService` (`PeriodicTimer` at `250 ms`) dispatching `< 1 KB` `RevealCharacters` deltas and ending rounds at `durationMs` OR `ActivePlayers.Count > 0 && ActivePlayers.All(p => SolvedPlayerIds.Contains(p))` (capping `RoundEnded` leaderboard to Top 15, `< 4 KB`, including `albumArtUrl`).
   * Implement `FinishGame` transition (`RoundSummary` -> `Finished`) broadcasting `GameEnded(totalRounds, finalLeaderboard)` (Top 15).
   * Crash/restart lease recovery (`owner_instance_id` + `heartbeat_utc > 5 s`) reconstructing `RoomRuntimeState` from Postgres `rounds` + `room_players` and emitting catch-up `RevealCharacters`.
   * Host round-relative drift adjustment (`> 400 ms` threshold on `roundAudioElapsedMs`), `RoundPaused` (> 6s heartbeat gap or Host `OnDisconnectedAsync` + 3s grace), `ResumePlayback` / `RoundResumed` (preserving `StartedAtUtc` and revealed mask), and rejecting `SubmitGuess` while `Paused` (`RoomPaused`).
3. **Async Persistence (`Channel<RoundSolveEvent>`):**
   * `RoundPersistenceHostedService` batching solves every `500 ms` or `50` items in a single Postgres transaction: `INSERT INTO round_results ... ON CONFLICT (round_id, player_session_id) DO NOTHING` (with `COALESCE(@eventUserId, rp.user_id)`) + idempotent `UPDATE room_players SET total_score = @authoritativeTotalScore`.

## Acceptance Criteria

- [x] Extensive `xUnit` coverage in `Musically.Tests` for `\b` sanitizer, `0–9` reveal weights, `min(dist, distWithoutThe)`, clamped decay math, pause/resume, backward drift dedupe, early-end guard, cooldowns, and `SemaphoreSlim` concurrency.
- [x] Zero synchronous DB calls on `SubmitGuess` or `RoomTickHostedService` tick path.
- [x] All `RevealCharacters` and guess payloads verified `< 1 KB`; Top-15 `RoundEnded` / `RoomRosterUpdated` verified `< 4 KB`.
