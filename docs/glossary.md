# Canonical Project Glossary (docs/glossary.md)

> **LLM instruction:** Single Source of Truth for domain language across Musically. Use these exact terms in code, tests, docs, and GitHub Issues.

## Domain Concepts

### Game / Room (`RoomRuntimeState`)
- **Definition**: An active or completed multiplayer trivia session keyed by uppercase `roomCode`, owning 1..20 sequential `GameRound`s, single-threaded Orleans `IRoomGrain` actor turn execution (`RoomGrain`), and persisted event/projection metadata in PostgreSQL.
- **Synonyms**: Session (AVOID for room), Lobby (only `RoomStatus.Lobby`).
- **Relationships**: Owned by one authenticated `Host` (`hostUserId` + SHA-256 `hostToken`); joined by 0..100 `Player`s.

### Game Round (`GameRound` / `RoomRoundPlanDto`)
- **Definition**: A configured stage (`gameRoundNumber` 1..20) within a `Game` having its own music source (`providerType`, `externalPlaylistId`), `songsPerRound` target (1..50, automatically capped if shorter), and rollup score.
- **Synonyms**: Stage, Wave (AVOID).
- **Relationships**: Contains 1..N `Song`s (`songNumber`); ends in `RoundSummary` and rolls points into the overall `Game` via `ScoringMode`.

### Song (`roundId` / `rounds` row)
- **Definition**: One track challenge inside a `GameRound`, identified by `roundId` (`Guid`), with normalized/sanitized `cleanTitle` + `artistName`, deterministic `revealSeed`, weighted dual-target `RevealSchedule`, and dual `titleMask` / `artistMask`.
- **Synonyms**: Track Challenge, Play Round (`RoundNumber` legacy field).
- **Relationships**: Plays exclusively on the `Host` audio device; transitions `Buffering` → `Playing` ↔ `Paused` → `SongSummary` (or `RoundSummary` on the final song of a `GameRound`).

### Song Points (`LastSongPoints`)
- **Definition**: Per-player points earned on the most recently completed `Song`, exposed on `PlayerSummaryDto.LastSongPoints` (Orleans `[Id(3)]` wire ordinal unchanged) and rendered as `+points` deltas on leaderboards. Replaces the pre-`GameRound` round-points term; persisted snapshots upcast v1 camelCase keys to `lastSongPoints` under schema v2.

### Dual-Target Reveal (`RevealTarget`: `Title` | `Artist`)
- **Definition**: Independent guessing targets on each `Song`, solvable in any order (`AnyOrder`), fed character-by-character from one shared frequency-tiered bag (`BuildCombined`).

### ScoringMode (`Absolute` | `Relative`)
- **Definition**: How `GameRound` points roll up into overall `Game` standings: `Absolute` sums round totals directly; `Relative` awards 1,000 Game pts to the round winner(s) and scales other players proportionally.

### Player Identity (`playerSessionId` vs `public_player_id` / `playerId`)
- **Definition**: `playerSessionId` is a secret CSPRNG UUIDv4 stored in browser `localStorage` and **never broadcast** (even to the Host); `playerId` (`public_player_id`) is the public `Guid` included in DTOs, leaderboards, and Host moderation commands (`AdjustPlayerScore`, `KickPlayer`). Optional registered profile `userId` (`users.user_id`) links via Logto BFF cookie or `POST /api/profile/claim-guest`.

### Host Admin Console (`/host/:roomCode?`)
- **Definition**: The private authenticated Host workspace where the Host creates rooms, plays audio exclusively (`IHostAudioPlayer` + Chromium `setSinkId` speaker selector), monitors the live song/answers/solve feed, controls transport (`Pause`/`Resume`/`Skip`/`Next`/`End`), edits upcoming per-round queues, and moderates players.
- **Synonyms**: Host View, Control Deck (AVOID `Stage` for the admin console).

### Stage Display (`/stage/:roomCode?dt=<displayToken>`)
- **Definition**: A strictly read-only, silent big-screen presentation page authorized by `roomCode` + `displayToken` (`DisplayGroup`), driven purely by SignalR server events (Lobby Room Code/QR/roster, Active Play letter masks + timer, Summary/Finished answer + dual chunked scoreboards) with zero audio, zero `playbackUri`, zero upcoming spoilers, and zero write mutations.
- **Synonyms**: Projector View, TV Screen (AVOID `Host View`).

### Display Token (`displayToken` / `display_token_hash`)
- **Definition**: A scoped per-room random bearer secret (SHA-256 hashed in Postgres `rooms.display_token_hash`) authorizing read-only `DisplayGroup` access; rotating it immediately disconnects prior Stage Display sessions without interrupting gameplay.

### Upcoming Song Queue (`QueuedTracks`)
- **Definition**: The server-materialized, persisted ordered list of `TrackId`s scheduled per `GameRound`. Played and active song slots are locked; unlocked upcoming slots support within-round drag reorder, swap, and search-and-add (`+1` song) from that round's assigned playlist.

### GitHub Issue Board
- **Definition**: `TannerBrunscheon/Musically`'s built-in repository Issue Board (`PlanningStatus`: `Todo`, `In progress`, `In review`, `Done`) synced with `status:*` labels.

### Room Options (`RoomOptionsDto`)
- **Definition**: The room configuration contract grouping four Lobby-locked gameplay sub-records (`ScoringRulesDto`, `RevealRulesDto`, `MatchingRulesDto`, `PacingRulesDto` — edited in the `Game Rules` tab via 4 built-in presets or `Custom`), live AV/pacing controls (`AutoAdvanceEnabled`, `SummaryDurationMs`, `ScoreboardRevealIntervalMs` — edited in `Settings`), and client-side Host Speaker routing.

### Game Rules Preset (`Classic` | `PartyCasual` | `HardcorePurist` | `SpeedBlitz` | `Custom`)
- **Definition**: Named template populating the full game-wide `Game Rules` ruleset (and initial `Settings` pacing defaults); editing any individual rule after picking a preset switches the active preset indicator to `Custom`.

### Player Pass (`PlayerPassedEvent`)
- **Definition**: Optional player action (enabled via `AllowPlayerPass`) allowing a player to forfeit remaining guesses on the active `Song` while keeping any already-earned partial points (`TitleAndArtist`) and counting as done toward `EndSongEarlyMode`.

### Room Event (`RoomEvent` / `room_events`)
- **Definition**: An immutable, sequence-ordered (`seq = 1..N`) domain fact emitted by a `Decide*` state transition on a `Game` and folded deterministically into `RoomRuntimeState` via `Apply(state, event)`.

### Room Snapshot (`room_snapshots`)
- **Definition**: A periodic serialized checkpoint of `RoomRuntimeState` keyed by `(roomCode, seq)` so crash recovery replays `snapshot + tail room_events` without scanning from `seq = 0`.

### Game Tape Replay (`/replay/:roomCode`)
- **Definition**: A strictly read-only, post-game (`RoomStatus.Finished`) timeline reconstruction built from a room's `room_events` stream, projecting public `playerId` solves, score swings, and deterministic letter reveals without exposing `playerSessionId` or `playbackUri`.

### Schema Version (`SchemaVersion` / `CurrentSchemaVersion`)
- **Definition**: An incremental, monotonic integer format number embedded on `RoomEventEnvelope` (`CurrentSchemaVersion = 1`) and `RoomRuntimeSnapshot` (`CurrentSchemaVersion = 2`) so serialization, upcasting, and replay can identify the payload schema without breaking existing persisted events or snapshots.
- **Synonyms**: Format version, Version tag.

### Upcaster Pipeline (`RoomEventSerializer.UpgradePayload()` / `RoomSnapshotMapper.UpgradeSnapshotPayload()`)
- **Definition**: A sequential `for`-loop upgrade chain (`1 → 2 → ...`) that transforms older-schema JSON payloads to the current `SchemaVersion` before deserialization, so the system reads every historical event and snapshot without tearing the event log. The snapshot v1→v2 step recursively renames legacy camelCase round-points keys to `lastSongPoints`. Throws `NotSupportedException` on unversioned (`< 1`) or future (`> CurrentSchemaVersion`) payloads.
- **Synonyms**: Forward-compatible upgrade chain.

### Match / Event Settings (`MatchEventSettingsDto`)
- **Definition**: Single-game format configuration (`CompetitionFormat`: `Solo` | `Teams`, `MaxTeamSize`, `AllowTeamCreationInLobby`, `RequireTeamCode`, `EventTitle`, `RequireRegisteredAccount`), edited in the Create a Room **`Setup`** tab and the bottom of the in-room **`Settings`** tab, Lobby-locked once Round 1 begins. Kept separate from `Game Rules` and its presets so `#67` League Settings can pre-fill these fields directly.

### Team (`RoomTeamState` / `CompetitionFormat.Teams`)
- **Definition**: An ephemeral per-room team entity identified by `teamId` (`Guid`), display `name`, and unique 4-character alphanumeric `teamCode`. Teammates guess independently; the team's song score is `max(member song score)`, round score sums those per-song maxes (plus any member `AdjustPlayerScore` deltas, clamped `>= 0`), and teams compete as **1 ranked entity** alongside solo entries in `Absolute` and `Relative` scoring. In `#55` Drink Raffles, teammates earn individual activity tickets while `song_winner` mints once per winning team and any raffle win excludes the whole team from further draws.

### Theme Round (`IsThemeRound` / `SecretThemeAnswer`)
- **Definition**: A `GameRound` where players try to identify the round's hidden theme (defaulting to the round's `playlistName` or a custom Host override) for Host-selected **Bonus Points** or **Raffle Tickets** (`#55`). Guesses arrive in a FIFO list with **no automatic matching**; the Host may select **multiple winning guesses**, and `/stage` reveals the theme according to `ThemeRevealTiming` (`OnSolve`, `EndOfRound`, `Never`). In `ScoringMode.Relative`, Theme Bonus points add **on top of** the normalized `RelativeRoundTargetPoints` rollup.

### Playlist Privacy (`HidePlaylistNames`)
- **Definition**: Game-wide rule (default **ON**) that keeps `roundPlaylistName` strictly **Host-only** on non-Theme rounds across `SongContextDto`, `SummaryDetailsDto`, and non-host `RoomSyncSnapshotDto` (never emitted to `/play` or `/stage`).

### Weekly League (`leagues` / `league_slug`)
- **Definition**: A recurring venue/trivia series owned by a founding League **Admin** with co-**Host** members (`league_members`), dedicated pages (`/leagues`, `/leagues/:slug`, `/leagues/:slug/manage`), separate **League Settings** (`league_settings_json`) and **Default Game Rules** (`default_rules_json`), optional persistent teams (`league_teams`), and standings aggregated dynamically from idempotent `league_match_results` rows written once on `GameFinished`.

### League Auto-Enroll (`LeagueAutoEnroll`)
- **Definition**: League setting (default **ON**) controlling whether walk-ins join the persistent League automatically. Applies to **both** formats: in a `Solo League`, signed-in drop-in players enroll into the Individual Roster and Standings; in a `Team League`, walk-in teams (including solo players as a team of 1) enroll as persistent `league_teams` and appear on Team League Standings immediately without invite approval.

### Regular Badge (`RegularDisplayLabel`)
- **Definition**: Per-League attendance badge (default label `"Regular"`, `RegularPercent = 40%`, `RegularWindowSize = 10`, `RegularCountExhibitionGames = true`) earned when `playedCount * 100 >= RegularPercent * min(completedLeagueGames, RegularWindowSize)` so `1/1` qualifies on Match 1. Tracked for both individuals and teams and displayed on qualifying individuals across leaderboards (respecting `ShowRegularOnStage` on `/stage`).

### Room Chat (`RoomChatMessageDto` / `ChatChannel`)
- **Definition**: Ephemeral in-room messaging stored in a bounded ring buffer inside `RoomGrain` memory (zero DB or `room_events` retention) with two channels: **Public Room Chat** (broadcast to `:host` + `:players`, never `:display`) and **Direct-to-Host** (private 1:1 thread routed strictly to `:host` + the sender's connection(s)). Host announcements appear in Public Room Chat with a `Host` badge; Host private replies route strictly back to the target player.

### Chat Options (`ChatOptionsDto`)
- **Definition**: Live-mutable `RoomOptionsDto` sub-record edited in the Host **`Settings`** tab: `Enabled` (default `true`), `AllowPublicChatDuringActivePlay` (default `true`), and `GlobalMute` (default `false`). When `GlobalMute` is on or public chat is disabled during active play, Public Room Chat is blocked for players while Direct-to-Host stays open (unless `Enabled = false`).

### Anti-Spoiler Filter (`ChatSpoilerFilter`)
- **Definition**: Pure in-memory guard executed on Public Room Chat during `Buffering`/`Playing`/`Paused` (and while an active Theme Round's theme is unrevealed). Uses standard/forgiving `GuessMatcher` + `TitleSanitizer` independent of the room's `#121` matching strictness to block messages matching the active song's Title, Artist, or hidden Theme answer, returning a private rejection notice to the sender.

### Season (`seasons` / `SeasonsEnabled`)
- **Definition**: An optional, opt-in competitive period inside a `Weekly League` (off by default via `LeagueSettingsDto.SeasonsEnabled = false`). When enabled, a League has at most one non-archived season at a time (`RegistrationOpen` → `Active` → `Archived`), scoping `/leagues/:slug` standings and roster views and enabling archived season history.

### Season Rules (`SeasonRulesDto`)
- **Definition**: Per-League default and per-Season scoring configuration edited in the dedicated **`Seasons`** tab on `/leagues/:slug/manage`: `SeasonScoringMode` (`Cumulative` | `NightlyPlacementPoints`), configurable placement points table, `DropLowestWeeks`, ordered `SeasonTiebreaker` list (`MatchWins`, `HighestSingleMatchScore`, `AverageScore`), and `DefaultRosterCarryOver` (`CarryOver` | `FreshRegistration`). Rules lock once the season's first `CountsTowardStandings = true` match completes.

### Season Roster (`season_rosters`)
- **Definition**: Per-season snapshot of participating entities (`Player` or `Team`) and their active members (`members_json`). Updates live during `RegistrationOpen` / `Active` (honoring `LeagueAutoEnroll` and departures) and freezes permanently when the season is `Archived` so historical records and trophies never rewrite.

### Voided Match (`is_voided` on `league_match_results`)
- **Definition**: A completed League match excluded reversibly by a League Admin (with `void_reason`, `voided_by_user_id`, `voided_at_utc`) from both Season Standings and the rolling `Regular` badge window while leaving the underlying `rooms` / `room_events` game tape intact.

### Season Champion (`season_champions`)
- **Definition**: Frozen award persisted when a season with at least one counted match is `Archived`, crowning every rank `1` entity (supporting exact-tie co-champions). For Teams, only active members present in `season_rosters` at close receive the trophy on `/profile`; departed players do not.

## Extended Technical & Operational Terms

- **PostgreSignalR Backplane**: SignalR scale-out adapter configured with `ChannelRouting.Shared`, prefix `musictrivia`, single shared `NpgsqlDataSource`, and `AddBackplaneTablePayloadStrategy` (`NOTIFY` 8 KB ceiling).
- **BFF Auth (`musically.auth`)**: Backend-for-Frontend authentication pattern where `.NET 11` holds OIDC secrets and sets an `HttpOnly; SameSite=Lax` cookie; Vue 3 holds zero tokens or auth SDKs.
- **Claim Guest Stats (`claim-guest`)**: Attaching unclaimed guest `room_players` and `round_results` rows (`user_id IS NULL`) to a newly signed-in user via secret `playerSessionId`.
- **Host Token (`hostToken`)**: High-entropy per-room bearer secret stored client-side in `sessionStorage` and hashed (SHA-256) in Postgres `rooms.host_token_hash`; recoverable for the owning `host_user_id`.
- **Round-Relative Elapsed Time**: `currentAudioPositionMs - startOffsetMs`, normalized across both HTML5 `<audio>` and Spotify Web Playback SDK.
- **Chunked Scoreboard Reveal (`ChunkedLeaderboardReveal.vue`)**: Stage Display summary presentation staging uncapped standings bottom-up at the configured `ScoreboardRevealIntervalMs` cadence (`0` / `1000` / `1500` / `2000 ms`); Stage reports completion via `NotifyStageRevealCompleted` before the server holds `SummaryDurationMs`.
- **Display Group (`room:{roomCode}:display`)**: Read-only SignalR group for Stage Display clients authenticated via `displayToken` (`rooms.display_token_hash`).
- **Room Blocklist (`room_kicked_players`)**: Persisted per-room eviction list keyed by `player_session_id` (and `user_id` when registered) blocking kicked players from rejoining across refreshes.
- **Deterministic Simulation Harness (`Musically.Tests/Simulation/`)**: Seeded PRNG + `FakeTimeProvider` test runner driving randomized multi-round streams of guesses, disconnects, drift spikes, queue edits, and crash recoveries against `Decide`/`Apply` to verify state-machine and replay invariants.
- **Event-Sourced Projection**: Asynchronous persistence pattern where `room_events` and `room_snapshots` are the sole authoritative recovery log while relational tables (`rooms`, `rounds`, `room_players`, `round_results`) remain read projections updated for profile stats, guest claims, and smoke/parity queries.
- **Single-Authority Grain Hydration**: Live-room recovery model where `RoomGrain` is the only state authority and rebuilds `RoomRuntimeState` from `room_snapshots` + tail `room_events`; edge joins pass no snapshot/metadata (only slim directory facts), `IRoomRosterReader` serves host pagination only while display rosters paginate from the hydrated grain, `IRoomRecoveryStore.ClaimAbandonedActiveRoomsAsync` only leases claimed `room_code` strings, and `RoomRecoveryService` wakes grains via `IRoomGrain.WakeRecoveredRoomAsync()` (which logs its hydration outcome).
