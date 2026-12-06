# Card 014: Paginated Full-Player Lobby & Clean Reveal-Only Play Screen

- **Status:** `in-progress` (`develop` / PR #18)
- **Depends On:** `004`, `012`

## Goal
Focus the pre-round and active-guess UI around suspense and large-room clarity: let hosts inspect **every joined player** in the lobby via pagination instead of a Top-15 cap, and strip live standings and the solve feed off the active guess screen so only the letter-reveal boards remain visible during play.

## Scope

1. **Paginated All-Players Pre-Round / Lobby Roster:**
   - **Backend (`Musically.API`):**
     - Currently `RoomRosterUpdated` and `LeaderboardPanel` cap `topPlayers` at `GameGroupNames.MaxLeaderboardEntries` (`15`).
     - Keep real-time broadcast deltas compact while exposing a paginated roster query (e.g., `GameHub.GetRoomPlayersPage(roomCode, page, pageSize)` returning `{ totalCount, page, pageSize, totalPages, players }`) sorted cleanly for lobby display (join order or alphabetical), usable by the Host in `RoomStatus.Lobby`.
   - **Frontend (`Musically.Web` — `HostView.vue`):**
     - Replace the Top-15-capped `"Joined Players"` `LeaderboardPanel` on the `RoomStatus.Lobby` screen with a paginated roster showing **all** connected players (**10 per page**), page controls (`Prev` / `Next` / page indicator), and total active count badge.
     - Automatically scroll / cycle through pages on a timed interval (advancing pages cleanly and **auto-looping** back to page 1 when `totalPages > 1`, with an option to pause auto-scroll or step manually via `Prev` / `Next`) so everyone in the room sees their name on the big screen without manual host interaction.
     - Automatically refresh or reconcile the active page cleanly when players join/leave via `RoomRosterUpdated`.

2. **Clean Reveal-Only Active Guess Screen:**
   - **`HostView.vue` (`Buffering` / `Playing` / `Paused`):**
     - Remove the **Top Standings** (`LeaderboardPanel`) column/card from the active playing screen.
     - Remove the **Live Solve Feed** (`solveFeed`) panel from the active playing screen and eliminate unused `solveFeed` UI clutter so players cannot tell who already solved or guess score order while a song is live.
     - Expand/center the **Live Reveal Board** layout (Song Title board + Artist board + countdown timer + host audio controls) as the primary focus during gameplay.
   - **`PlayerView.vue`:**
     - Ensure no live standings or other-player solve feed appears on the player's active guessing screen; keep only the reveal boards, guess input, personal solve status badges, and round progress.

## Acceptance Criteria
- [x] A lobby with 40+ joined players auto-scrolls across pages showing every player (not capped at 15) and also supports manual `Prev`/`Next` navigation.
- [x] During active play (`Playing` / `Paused` / `Buffering`), neither standings nor solve feed are shown on the main guess/host reveal screen.
- [x] Backend unit tests, Vue unit tests (`views.spec.ts`), and `npm run build` pass with zero warnings.
