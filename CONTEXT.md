# Canonical Project Glossary (CONTEXT.md)

> **LLM instruction:** Single Source of Truth for domain language across Musically. Use these exact terms in code, tests, docs, and GitHub Issues.

## Domain Concepts

### Game / Room (`RoomRuntimeState`)
- **Definition**: An active or completed multiplayer trivia session keyed by uppercase `roomCode`, owning 1..20 sequential `GameRound`s, in-memory `SemaphoreSlim(1, 1)` synchronization, and persisted metadata in `rooms`.
- **Synonyms**: Session (AVOID for room), Lobby (only `RoomStatus.Lobby`).
- **Relationships**: Owned by one authenticated `Host` (`hostUserId` + SHA-256 `hostToken`); joined by 0..100 `Player`s.

### Game Round (`GameRound` / `RoomRoundPlanDto`)
- **Definition**: A configured stage (`gameRoundNumber` 1..20) within a `Game` having its own music source (`providerType`, `externalPlaylistId`), `songsPerRound` target (1..50, automatically capped if shorter), and rollup score.
- **Synonyms**: Stage, Wave (AVOID).
- **Relationships**: Contains 1..N `Song`s (`songNumber`); ends in `RoundSummary` and rolls points into the overall `Game` via `ScoringMode`.

### Song (`roundId` / `rounds` row)
- **Definition**: One track challenge inside a `GameRound`, identified by `roundId` (`Guid`), with normalized/sanitized `cleanTitle` + `artistName`, deterministic `revealSeed`, weighted `RevealSchedule`, and dual `titleMask` / `artistMask`.
- **Synonyms**: Track Challenge, Play Round (`RoundNumber` legacy field).
- **Relationships**: Plays exclusively on the `Host` audio device; transitions `Buffering` → `Playing` ↔ `Paused` → `SongSummary` (or `RoundSummary` on the final song of a `GameRound`).

### Dual-Target Reveal (`RevealTarget`: `Title` | `Artist`)
- **Definition**: Independent guessing targets on each `Song`, solvable in any order (`AnyOrder`), fed character-by-character from one shared frequency-tiered bag (`BuildCombined`).

### ScoringMode (`Absolute` | `Relative`)
- **Definition**: How `GameRound` points roll up into overall `Game` standings: `Absolute` sums round totals directly; `Relative` awards 1,000 Game pts to the round winner(s) and scales other players proportionally.

### Player Identity (`playerSessionId` vs `public_player_id` / `playerId`)
- **Definition**: `playerSessionId` is a secret CSPRNG UUIDv4 stored in browser `localStorage` and **never broadcast**; `playerId` (`public_player_id`) is the public `Guid` included in DTOs and leaderboards. Optional registered profile `userId` (`users.user_id`) links via Logto BFF cookie or `POST /api/profile/claim-guest`.

### GitHub Project Board (`Project #1`)
- **Definition**: `TannerBrunscheon`'s GitHub Project V2 #1 ("Musically") tracking issues across `Todo`, `In Progress`, `In Test`, and `Done` columns synced with `status:*` labels.
