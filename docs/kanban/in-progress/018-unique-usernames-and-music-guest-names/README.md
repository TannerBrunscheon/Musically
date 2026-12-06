# Card 018: Globally Unique Usernames & Music-Themed Random Guest Names

- **Status:** `in-progress` (`develop` / PR #17)
- **Depends On:** `002`, `004`

## Goal
Ensure every player identity across rooms and lifetime accounts has a **globally unique username** stored in PostgreSQL, automatically generate fun **music-themed random usernames** for guests, and carry a guest's played username cleanly into their account when they sign up after a game to claim their stats.

## Scope

1. **Database-Enforced Uniqueness (`Musically.Database` & `Musically.API`):**
   - **Flyway Migration (`users` & `room_players`):**
     - Add a case-insensitive unique index on `users(LOWER(display_name))` (with safe deterministic backfill/suffixing if any pre-existing test rows collide) so registered usernames are globally unique across Musically.
     - Add a case-insensitive unique index per room on `room_players(room_code, LOWER(display_name))` so no two players in the same room can share a username.
   - **Collision & Reserved-Username Guards:**
     - In `RoomEngineService.JoinRoomAsPlayerAsync`:
       - Reject joins if another active `playerSessionId` in the room already holds that username (case-insensitive).
       - Reserve **registered account usernames** (`users.display_name`): guests cannot join a room using a username owned by an existing registered user account, while an authenticated user cleanly joins with their own username.
     - In `UserSyncService` (Logto OIDC login sync) and `ProfileController.UpdateDisplayName`:
       - Fix `UpsertUserFromPrincipalAsync` (`ON CONFLICT (logto_subject) DO UPDATE`) so re-logins **never overwrite** an already-saved Musically `users.display_name` with the incoming OAuth/Logto display name.
       - Enforce global case-insensitive uniqueness when creating/updating a user's username and return structured validation (`username_taken`) if already claimed.

2. **Music-Themed Random Guest Username Generator (`Musically.API` + `Musically.Web`):**
   - Generate fun, readable music-themed guest handles (e.g., combining music adjectives/nouns like `VinylFox`, `TrebleMaker`, `BassDropBen`, `SynthOtter`, `DiscoDuck`, `JazzHands`, plus an optional short tag on collision) checked for availability against `users` and the target room.
   - In **`PlayerView.vue` Join Screen:**
     - Pre-fill a freshly generated music-themed username for unauthenticated guests, include a **"Shuffle Name"** button, and let guests customize it before joining (showing clear inline validation if taken).
     - Pre-fill authenticated users' registered `DisplayName` automatically.

3. **End-of-Game Sign-Up & Stat Claim with Played Username (`ProfileController` + `PlayerView.vue`):**
   - When a guest finishes a game and signs up / logs in to save stats (`ClaimGuestAsync` / post-login callback):
     - Carry the guest's played `DisplayName` + `PlayerSessionId` cleanly through login return state so first-time sign-ups automatically save their played guest username onto the new `users` row (while an existing registered account keeps its own username and merges the guest session stats cleanly).

## Acceptance Criteria
- [x] PostgreSQL enforces case-insensitive uniqueness on `users.display_name` and per-room `room_players(room_code, display_name)`.
- [x] Guests cannot pick a duplicate name in a room or squat on an already-registered user's username.
- [x] Guests joining `/play/:roomCode` get a pre-filled, fun music-themed random username with a Shuffle option (and can customize it if available).
- [x] Signing up after a game as a guest preserves the played username onto the new account (when registering fresh) and claims `ClaimGuestHistory` stats cleanly.
- [x] Backend unit/Postgres integration tests and Vue view tests pass cleanly.
