# Deterministic Simulation Harness & Extension Hooks (`#55`, `#56`)

> **Canonical Reference (`#75` Slice 2 · ADR 9):** Describes Musically's deterministic simulation architecture in [`Musically.Tests/Simulation/`](../../Musically.Tests/Simulation/README.md) and defines the extension pattern for upcoming features ([#55 Drink Raffles](https://github.com/TannerBrunscheon/Musically/issues/55) and [#56 Teams Mode](https://github.com/TannerBrunscheon/Musically/issues/56)).

## How the Simulation Loop Works

Because all domain mutations flow through Layer `0` immutable `RoomEvent` records and `RoomEventReducer.Apply` with zero `DateTimeOffset.UtcNow` or blocking DB I/O inside decisions/appliers, `RoomSimulationRunner.RunSeed(seed)` runs full multi-round games purely in RAM in sub-millisecond time:

1. **Deterministic Clock (`SimulationClock`):** Monotonic `TimeProvider` initialized at a fixed epoch (`2024-06-01T12:00:00Z`), advanced explicitly per action or tick.
2. **Seeded Chaos Executor (`SimulationActionExecutor`):** Drives `System.Random(seed)` (seeded `Guid`s, weighted chaos probabilities, precomputed SHA-256 test tokens) directly against engine `Decide*` decisions and `RoomEvent` application:
   - Guesses (`ExactTitle`, `ExactArtist`, fuzzy typos via `GuessMatcher`, deliberate wrong guesses triggering the `1,000 ms` cooldown).
   - `250 ms` reveal & auto-advance ticks (`RoomTickDecisions`, `SummaryTickDecisions`, `ResetAutoAdvanceAfterFailure`).
   - Audio playback start, pause, resume, skip, and forward/backward drift spikes (`> 400 ms` threshold).
   - Host disconnects (`> 3 s` grace pause), heartbeat timeouts (`> 6 s` auto-pause), host rejoins & token recovery.
   - Mid-game queue edits (`Reorder`, `Replace`, `Add`, `Remove`, `Shuffle`, `QueueShrunkSummaryCompleted`), score moderation (`AdjustScore` clamped at `0`, `KickPlayer`), room option edits, stage reveal completions, and mid-game `RoomEventStream.Replay` crash restarts.
3. **Continuous Invariant Oracle (`RoomInvariantChecker`):** Verifies on **every step**:
   - Legal `RoomStateMachine.CanTransition` progression and contiguous `EventStream.LastSeq`.
   - Monotone `RevealedIndices` / `RevealedArtistIndices` (never un-reveals on backward drift) and schedule parity right after ticks.
   - Non-negative scores (`TotalScore`, `CurrentRoundScore`, `CurrentSongScore`, `RoundScoresByRound`) and `Relative` max-normalization bounds (`<= TotalRounds * 1000`).
   - Strict kick exclusion across `PlayersBySessionId` and active solved dictionaries.
   - Full live-vs-replay equivalence via `RoomEventStream.Replay`.

All failure messages print `[Seed={seed}, Step={step}]` so any chaos bug reproduces deterministically.

---

## Extension Pattern for `#55` (Drink Raffles)

When `#55` adds extensible `IRaffleTicketRule` evaluators and `RaffleOptionsDto`:

1. **Causal Events (`Musically.API/Game/Events/`):**
   - `RaffleTicketsMintedEvent` (sequential ticket codes `#001..#NNN`, `RuleKey`, reason label, song reference, holder session/team key — evaluated once when a song completes into `SongSummary` / `RoundSummary` / `Finished`).
   - `RaffleTicketDrawnEvent` (`TicketCode`, winning holder key, drawn at summary/finished timestamp).
   - `RaffleTicketClaimedEvent`, `RaffleTokenHandedOutEvent`, `RaffleTicketVoidedEvent`.
2. **Simulation Driver Additions (`SimulationActionExecutor`):**
   - Weighted actions during `SongSummary` / `RoundSummary` / `Finished`: `DecideDrawDrinkTicket`, `DecideClaimDrinkTicket`, `DecideMarkTokenHandedOut`, `DecideVoidAndRedrawTicket`.
   - Randomize Lobby raffle configs (toggle `song_participation`, `song_winner`, and overlapping `song_score_suffix` entries such as `*11` -> `1` and `*111` -> `11`), plus attempts to mutate rules after Round 1 starts (asserting server rejection).
3. **Mandatory Invariants (`RoomInvariantChecker`):**
   - **Lobby Lock:** Raffle rules never change once `CurrentGameRoundNumber >= 1`.
   - **Idempotent Participation & Ties:** `song_participation` awards at most once per song per eligible entrant (`>= 1` guess submitted); `song_winner` awards all tied `#1` song scorers equally.
   - **Longest-Suffix Precedence:** Suffix rule evaluation awards only the highest-precedence match (e.g., song score ending in `111` mints `11` total, never `1 + 11`).
   - **Draw Eligibility & Disconnect Retention:** Drawn winners are always currently connected, non-kicked, non-excluded-by-prior-win holders; disconnected players retain unspent tickets and become eligible again upon reconnect.

---

## Extension Pattern for `#56` (Teams Mode)

When `#56` adds table/team grouping:

1. **Causal Events (`Musically.API/Game/Events/`):**
   - `TeamCreatedEvent` (`TeamCode`, `TeamName`, max size) and `PlayerJoinedTeamEvent` (`PlayerSessionId`, `TeamCode`), valid strictly in `RoomStatus.Lobby`.
2. **Simulation Driver Additions (`SimulationActionExecutor`):**
   - In `Lobby`: mix solo joins, `CreateTeam`, `JoinTeam`, over-capacity rejection checks, and post-Lobby join attempts (asserting team roster immutability after Round 1 begins).
   - Integrate first-tap team claim simulation alongside `#55` draws so a random connected teammate claims and places the entire team on raffle cooldown.
3. **Mandatory Invariants (`RoomInvariantChecker`):**
   - **Team Score Aggregation:** For every team and song, team song score equals `max(teammate song scores)` (never the sum across teammates).
   - **`Relative` Entity Normalization:** Ranking denominators count each team (`>= 1` member) as **one** ranked entity alongside solo players (`Relative` team round scores stay within `0..1000`).
   - **`EndSongEarly` Gate:** Early song completion occurs **only** when every connected individual player across all teams and solo seats has solved both Title and Artist.
   - **1-Per-Team Raffle Parity (`#55` + `#56`):** Teams mint one set of tickets per song achievement and move into winner exclusion together after any teammate taps Claim.
