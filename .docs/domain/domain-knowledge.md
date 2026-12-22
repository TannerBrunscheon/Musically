# Domain Knowledge — Musically

Authoritative spec for Musically's state machine, sanitization, progressive reveals, guess matching, and scoring math. All code and tests derive directly from these rules.

## Index
- 1. Host-Led Paradigm & State Machine
- 2. Title Sanitizer
- 3. Unified Progressive Reveal Schedule (`BuildCombined`)
- 4. Dual-Target Guess Matching & Cooldown
- 5. Authoritative Decay & Rollup Scoring
- 6. Stage, Queue, Room Options & Moderation
- 7. Single Authoritative Grain Hydration & Recovery
- 8. Teams Mode & Match / Event Settings
- 9. Theme Rounds & Playlist Privacy

## 1. Host-Led Paradigm & State Machine
- **Single Audio Source:** Audio plays exclusively on the **Host** browser (`IHostAudioPlayer`). Player clients never stream audio or receive `playbackUri` / OAuth tokens.
- **Room States (`RoomStatus`):**
  - `Lobby (0)` → `Buffering (1)` on `StartNextRound` (Host only gets `LoadTrack`).
  - `Buffering (1)` → `Playing (2)` ONLY when Host invokes `ConfirmPlaybackStarted`.
  - `Playing (2)` → `Paused (3)` on Host `PausePlayback`, Host heartbeat miss (`> 6,000 ms`), or disconnect grace timeout (`3,000 ms`). Guesses are rejected (`RoomPaused`).
  - `Paused (3)` → `Playing (2)` on `ResumePlayback` (`PausedDurationMs` accumulates without resetting `StartedAtUtc` or masks).
  - `Buffering (1)` / `Playing (2)` / `Paused (3)` → `SongSummary (6)` or `RoundSummary (4)` on Host `SkipCurrentSong`, `effectiveElapsedMs >= durationMs`, or `EndSongEarlyEnabled && ActivePlayers.Count > 0 && ActivePlayers.All(solved both Title & Artist)`.
  - `SongSummary (6)` → `Buffering (1)` (`StartNextRound` or auto-advance).
  - `RoundSummary (4)` → `Buffering (1)` (`StartNextRound`) or `Finished (5)` (`FinishGame` / final song of final round).
- **Audio Drift Sync:** Host sends `SyncPlaybackTime` every `2,000 ms` with round-relative `currentAudioPositionMs - startOffsetMs`. Server adjusts `DriftAdjustmentMs` when `|delta| > 400 ms`, deduplicating already-revealed character indices on backward drift.

## 2. Title Sanitizer
Before generating masks or matching answers, iteratively strip trailing parenthetical/bracketed tags and hyphenated suffixes matching word-bounded `\b(remaster(?:ed|ing|s)?|radio edit|version|live|deluxe|bonus)\b` (case-insensitive; e.g., `Oliver's Army` stays intact). Preserve `feat.` / `ft.` / `featuring` credits cleanly. Unedited `DisplayTitle` and `DisplayArtist` are revealed at summary end.

## 3. Unified Progressive Reveal Schedule (`BuildCombined`)
Proportional to `durationMs` (default `60,000 ms`):
1. `0 ms`: Reveal all non-alphanumeric characters (spaces, `'`, `&`, punctuation) on both Title and Artist masks.
2. `0 – 4/30 * durationMs` (`0–8s`): Pure listening window — zero letters/digits revealed.
3. `4/30 – 24/30 * durationMs` (`8–48s`): Pool Title and Artist positions into **one shared frequency-tiered shuffled bag** prioritizing low-frequency consonants/digits (`Q, Z, X, J, K, V, W, Y, 0–9`) before common letters (`E, T, A, O, I, N, S`), revealing ~75% evenly across the window.
4. `24/30 – 28/30 * durationMs` (`48–56s`): Rapidly reveal all remaining hidden characters before round end.

## 4. Dual-Target Guess Matching & Cooldown
- Players solve `Title` and `Artist` separately in any order (`AnyOrder`). Repeating an already-solved target returns `AlreadySolvedTitle` / `AlreadySolvedArtist` with **0 ms** cooldown.
- Wrong guesses apply a `1,000 ms` per-player cooldown returning `GuessRejected(roundId, reason, 1000)` to `Clients.Caller`.
- **Normalization:** Lowercase, `FormD` diacritic strip, strip punctuation (`'`, `.`, `!`, `?`, `-`, `&`, `,`, `:`, `$`), collapse whitespace. Match against both space-collapsed and space-stripped forms of `target` and `targetWithoutLeadingThe` (plus individual credited artists on Artist checks).
- **Damerau-Levenshtein Thresholds:** Normalized target length `<= 4` → exact (`distance == 0`); length `5–9` → `distance <= 1`; length `>= 10` → `distance <= 2`.

## 5. Authoritative Decay & Rollup Scoring
- Per-part (`Title` and `Artist`) song score (`[75, 500]`, combined `[150, 1000]` under Classic defaults; configurable via `ScoringRulesDto`):
  - **Decay Curves (`DecayCurve`, isolated in a single strategy table for easy tuning):**
    - `Linear` *(Classic)*: `max - t * range` — *"Points drop at a steady, even pace from start to finish."*
    - `Flat`: `max` — *"Same points no matter when you answer during the song."*
    - `Stepped`: `t < 0.25 -> max`, `< 0.50 -> min + 0.67 * range`, `< 0.75 -> min + 0.33 * range`, `>= 0.75 -> min` — *"Points drop in 4 clear steps every quarter of the song."*
    - `Exponential`: `min + range * (1 - t)^2` — *"Points drop faster early, rewarding quick guesses."*
  - Where `t = clamp(effectiveElapsedMs, 0, durationMs) / durationMs` and `range = maxPoints - minFloorPoints` (all `floor`ed to integer).
- **Wrong Guess Penalty (`WrongGuessPenalty`):** Deducted once per wrong guess submission (not on `AlreadySolved*`, cooldown, or paused). Player round total and game total clamp at `>= 0` (never negative).
- **Target Scoring (`RequiredTargets`):** In `TitleAndArtist` mode, points split by `TitlePointSharePercent` (Classic `50%`). In `TitleOnly`, `ArtistOnly`, or `TitleOrArtist` modes, the solved target awards `100%` of decayed song points.
- **Round-to-Game Rollup (`ScoringMode`):**
  - `Absolute (0)`: `GameScore += SongPoints` directly.
  - `Relative (1)`: Round top scorer(s) (`maxRoundScore > 0`) receive `RelativeRoundTargetPoints` (Classic `1,000`) Game pts; other players earn `round(playerRoundScore / maxRoundScore * RelativeRoundTargetPoints)` recalculated on `RoundSummary`.
- **Song Points Snapshot (`PlayerSummaryDto.LastSongPoints`):** Each player summary carries the points earned on the most recently completed `Song` as `LastSongPoints` (Orleans `[Id(3)]`, ordinal unchanged), surfaced as `+points` deltas on leaderboards. Persisted snapshot schema v2 upcasts legacy v1 camelCase round-points keys to `lastSongPoints`.
- Scoreboards are uncapped via `GetRoomScoreboards`, sorted descending; Stage reveals bottom-up at `ScoreboardRevealIntervalMs` (`0, 1000, 1500, 2000 ms`) and emits `NotifyStageRevealCompleted` (or Host invokes `CompleteScoreboardReveal`) before server starts `summaryDurationMs` hold (offline-Stage calculated fallback).

## 6. Stage, Queue, Room Options & Moderation
- **Room Options Lifecycle & Sub-Record Shape:** `RoomOptionsDto` groups nested rule records (`ScoringRulesDto`, `RevealRulesDto`, `MatchingRulesDto`, `PacingRulesDto`) plus live AV/pacing controls (`AutoAdvanceEnabled`, `SummaryDurationMs`, `ScoreboardRevealIntervalMs`).
  - **`Game Rules` tab (Lobby-locked):** Houses all 4 rule sub-records (`ScoringMode`, Scoring, Reveals, Guessing/Matching, `AllowPlayerPass`, `EndSongEarlyMode` replacing legacy `EndSongEarlyEnabled`, `EndSongEarlyThreshold`, `LockRoomAfterStart`, `HideLiveScoresUntilSummary`, `ShowStageSolvers`). Editable in Setup/Lobby; locked once Round 1 starts.
  - **`Settings` tab (live):** Houses `AutoAdvanceEnabled`, `SummaryDurationMs` (default `10000` ms, clamped `[3000, 30000]`), `ScoreboardRevealIntervalMs`, Speaker routing, and Display Token.
  - **Built-in Presets:** `Classic`, `Party / Casual`, `Hardcore Purist`, and `Speed Blitz` populate the full ruleset (and may initialize `Settings` defaults like `AutoAdvanceEnabled` / `SummaryDurationMs`); any manual rule edit switches the indicator to `Custom`.
  - **Required Targets Visibility:** In `TitleOnly` / `ArtistOnly` modes, only the required target's mask is shown and revealed on `/stage` and `/play` during active play; both full Title and Artist are revealed at `SongSummary`.
  - **Player Pass (`AllowPlayerPass`):** When enabled, `/play` exposes **Give Up / Pass** emitting `PlayerPassedEvent`. Passing after a partial solve in `TitleAndArtist` keeps earned part points, locks further guesses for that song, and counts toward `EndSongEarlyMode` completion (alongside solvers and `MaxGuessesPerSong`-locked players).
  - **Per-Round Rules:** `SetRoundSongCount` and `UpdateRoundPlaylist` on unstarted rounds stay in `Song Queue`.
  - `RoomOptionsDto` is embedded as a value object on `RoomRuntimeState`, `RoomCreatedEvent`, `RoomOptionsUpdatedEvent`, `RoomRuntimeSnapshot`, and `CreateGameRoom`.
- **Read-Only Silent Stage:** `/stage/:roomCode?dt=<displayToken>` authenticates via SHA-256 `display_token_hash` into `DisplayGroup`, receives display events only (zero audio/`playbackUri`/upcoming tracks), and makes zero room mutations; rotating `displayToken` disconnects stale tabs immediately.
- **Within-Round Queue:** Each `GameRound` persists ordered `queued_track_ids` (avoiding cross-round duplicates where possible). Played/active slots lock; reorder, swap, `+1` add (max 50), song removal, `SetRoundSongCount`, and `ShuffleRoundQueue` stay strictly within that round's playlist; unstarted-round playlist changes replace that round's pool.
- **Score Adjustment:** Applies `+/- deltaPoints` to any started/current `gameRoundNumber` (floor `>= 0`), persists to Postgres, and recomputes `Absolute`/`Relative` totals live.
- **Kick:** Evicts connections (`"Removed from room"`), persists `player_session_id` (`+ user_id`) in `room_kicked_players`, and removes player from active rosters/`HaveAllActivePlayersSolved()`.

## 7. Single Authoritative Grain Hydration & Recovery
- **Sole Hydration Path:** Live `RoomRuntimeState` hydrates exclusively inside Orleans `RoomGrain` from `room_snapshots` + tail `room_events` (`RoomSnapshotMapper.Restore`, or `RoomEventStream.Replay` when no snapshot exists) via `IRoomEventReaderGateway`. Cold activation, join-time on-demand hydration, and startup recovery wake all share this one seam.
- **No Edge-Supplied State:** Edge join services (`RoomMembershipService`, `StageDisplayService`) never pass a DB snapshot or music-source metadata into grain turns; joins pass only slim directory facts (room code, caller public ID/total score, active-player count floor), and `IRoomRosterReader` retains host pagination only — display rosters are served exclusively from the hydrated grain via the grain-backed Stage pagination path (no relational display-roster fallback).
- **Atomic Recovery Lease:** `IRoomRecoveryStore.ClaimAbandonedActiveRoomsAsync` expires stale rooms (`> 3 h` `Lobby`, `> 65 min` active → `Finished`) and atomically claims stale active rooms, returning only `room_code` strings. `RoomRecoveryService` wakes each claimed grain via `IRoomGrain.WakeRecoveredRoomAsync()`, which logs its hydration outcome (information when event-backed state is hydrated, warning when none exists); legacy relational recovery records/helpers are removed and pre-cutover rows are not migrated.

## 8. Teams Mode & Match / Event Settings
- **Match / Event Settings (`MatchEventSettingsDto`):** Stores `CompetitionFormat` (`Solo = 0`, `Teams = 1`, numeric enum for SignalR parity), `MaxTeamSize` (`2..12`, default `6`), `AllowTeamCreationInLobby` (`true`), `EventTitle`, `RequireRegisteredAccount` (`false`), and `ShowTeamMembersOnStage` (`true`, live non-locked toggle mutable anytime). Supplied atomically on `CreateGameRoom` / `ReplaceAndCreateGameRoom` and editable via `UpdateMatchSettings` (`ShowTeamMembersOnStage` stays hot after Round 1; all other fields lock in `Lobby`); switching `Teams -> Solo` clears teams.
- **Team Codes & Membership:** Joining a team always requires its 4-character unambiguous team code. Teams may be renamed in `Lobby` via `RenameTeam`. Late joiners score forward-only.
- **Max-Score Rollup & Rankings:** A team's per-song score is `max(member song scores)` on that song. Round score is the sum of per-song team scores plus `AdjustPlayerScore` deltas for members (clamped `>= 0`). Song/Round/Game leaderboards rank 1 entry per team alongside solo players in both `Absolute` and `Relative` scoring modes. `PlayerSummaryDto.TeamMembers` is populated on full `RoomScoreboardsDto` pulls and stripped from `< 4 KB` `SummaryDetailsDto` push previews.
- **Stage & Player Parity:** Stage Lobby pagination treats each team as 1 entity (member pills gated by `ShowTeamMembersOnStage`). Post-reveal Stage standings keep Top-3 podium pinned while ranks `#4..#N` auto-paginate. On `/play`, personal Song/Round/Game/Final rank resolves to the player's team rank via `myTeamId` (with `displayName` / `teamMembers` fallback).
- **Drink Raffles Seam (`#55`):** `RaffleDecisions` passes `player.TeamId`, enabling single-mint `song_winner` tickets per winning team and team-level cooldown exclusions.

## 9. Theme Rounds & Playlist Privacy
- **Playlist Privacy (`ThemeRulesDto.HidePlaylistNames`, default `true`):** Keeps `roundPlaylistName` strictly **Host-only forever** on non-Theme rounds (`SongContextDto`, `SummaryDetailsDto`, and non-host `RoomSyncSnapshotDto` scrub it to `null`).
- **Per-Round Authoring (`V13__round_theme_settings.sql`):** Stored on `game_round_configs` (`is_theme_round`, `secret_theme_answer`, `theme_reveal_timing`, `theme_reward_type`). Edited in the `Song Queue` Round Header Gear (`⚙`) dropdown (locked once the round starts).
- **FIFO Guessing & Multi-Winner Awards:** 1 guess per player per song (even in Teams mode), zero automatic matching, Host may pick **multiple winning guesses**. Bonus Points (default `500`) and Raffle Tickets (default `1`) deduplicate per distinct winning `TeamId` in Teams mode. Theme Bonus points add **on top of** `RelativeRoundTargetPoints` (`1,000` pts).
- **Reveal Timing & Undo:** `OnSolve` reveals immediately on `/stage`; `EndOfRound` reveals at `RoundSummary` and is the **only** mode allowing Undo/Reopen (until `RoundSummary` ends); `Never` keeps the theme hidden on `/stage`. `CloseThemeGuessesOnSolve` closes `/play` input after the first winner without spoiling `/stage`.
