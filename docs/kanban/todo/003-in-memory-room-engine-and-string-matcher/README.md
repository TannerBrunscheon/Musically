# Card 003 — In-Memory Room Engine & String Matcher (Milestone 2)

- **Status:** `todo`
- **Depends On:** `002`

## Goal

Build the zero-sync-DB-I/O in-memory game engine, multi-replica single-owner tick loop, gameplay algorithms, and asynchronous batch persistence pipeline.

## Scope

1. **Pure Gameplay Services (`Musically.API/Game/`):**
   * `TitleSanitizer`: Strip parenthetical/bracketed tags and hyphenated suffixes matching `(feat\.|ft\.|remaster|radio edit|version|live|deluxe|bonus)`.
   * `RevealScheduleBuilder`: Immediate non-alphanumeric chars at `0 ms`, silence `0–4,000 ms`, weighted low-frequency-first reveals `4,000–24,000 ms` (~75% letters), rapid completion `24,000–28,000 ms`.
   * `GuessMatcher`: Lowercase, diacritic stripping, punctuation removal, whitespace collapse, optional leading `"the "` stripping, and Damerau-Levenshtein thresholds (`<=4: 0`, `5–9: <=1`, `>=10: <=2`).
   * `ScoreCalculator`: `max(150, floor(1000 - (effectiveElapsedMs / 30000) * 850))`.
2. **In-Memory Concurrency & Tick Loop:**
   * `RoomRuntimeState` with dedicated `SemaphoreSlim(1, 1)`, immutable round config, mutable round state, and `1,000 ms` wrong-guess cooldown tracking.
   * `RoomTickHostedService` (`PeriodicTimer` at `250 ms`) dispatching `< 1 KB` `RevealCharacters` deltas and ending rounds at `30,000 ms` or 100% solved.
   * Single-owner lease heartbeat (`owner_instance_id` + `heartbeat_utc`) and `> 5 s` stale-room claim + deterministic reconstruction from Postgres `rounds`.
   * Host drift adjustment (`> 400 ms` threshold) and mid-round disconnect pause/resume.
3. **Async Persistence (`Channel<RoundSolveEvent>`):**
   * `RoundPersistenceHostedService` batching solves every `500 ms` or `50` items via Npgsql bulk `INSERT ... ON CONFLICT DO UPDATE`.

## Acceptance Criteria

- [ ] Extensive `xUnit` coverage in `Musically.Tests` for sanitizer, reveal scheduler, Damerau-Levenshtein edge cases, decay math, cooldowns, and `SemaphoreSlim` concurrency.
- [ ] Zero synchronous DB calls on `SubmitGuess` or `RoomTickHostedService` tick path.
- [ ] All outbound `RevealCharacters` and `GuessAccepted`/`GuessRejected` payloads verified `< 1 KB`.
