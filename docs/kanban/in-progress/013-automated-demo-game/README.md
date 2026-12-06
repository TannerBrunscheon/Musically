# Card 013: Automated Demo Game Runner & Realistic Bot Crowd

- **Status:** `in-progress` (`develop` / PR #15)
- **Depends On:** `006`, `012`

## Goal
Provide a zero-API-change automated demo game and crowd-bot runner in `Musically.LoadTest` (`--mode demo-game`) plus [scripts/demo-game.sh](../../../../scripts/demo-game.sh) so anyone can jump into a live Musically room with realistic staggered bot solvers and watch organic leaderboard movement.

## Scope
1. **Automated Host + Bot Crowd (`./scripts/demo-game.sh local` / `host`):**
   - Creates a room via `GameHub`, connects 15 named bots (`AriaBeats`, `VinylVince`, etc.), prints the `/play/<ROOM_CODE>` link, waits for a human player to join (or `Enter` / timeout), drives 60s rounds with `ConfirmPlaybackStarted` and `2s` `SyncPlaybackTime` heartbeats, pauses cleanly on round summaries, and prints Final Podium standings.
2. **Zero-Cookie Browser-Hosted Crowd (`./scripts/demo-game.sh remote <ROOM_CODE>`):**
   - Attaches bots to any room created in a browser at `/host` (preserving real speaker audio and custom Spotify or Demo Pack playlists).
3. **Staggered Realistic Scheduling (`DemoBotScheduleBuilder`):**
   - Tiers bots into `Fast`, `Balanced`, and `Casual` speed/accuracy profiles, mixes Artist-first vs Title-first guesses, adds occasional misses, and keeps single-target casual bots so 60s rounds do not terminate early.

## Verification
- Unit tests in `Musically.Tests/LoadTestHarnessTests.cs` (`179/179` passing).
- Live Docker Compose end-to-end run (`./scripts/demo-game.sh local --bots 12 --rounds 1`).
