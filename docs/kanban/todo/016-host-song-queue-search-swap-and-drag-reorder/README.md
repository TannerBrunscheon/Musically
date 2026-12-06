# Card 016: Host Upcoming Song Queue, Playlist Search, Track Swap & Drag Reorder

- **Status:** `todo`
- **Depends On:** `005` *(coordinate queue slot labels cleanly with `015` Songs/Rounds if `015` is implemented first)*

## Goal
Give the Host live editorial control over the room's music lineup: display upcoming queued songs directly on the Host screen and let the host **click-and-drag to reorder**, **swap an upcoming song** for another track from the playlist, or **search the playlist to add/queue tracks**.

## Scope

1. **Host-Only Queue & Full Playlist Access (`Musically.API`):**
   - Track the full **playlist pool** (`AvailablePlaylistTracks`) alongside the room's ordered **upcoming song queue** (`QueuedTracks`) inside `RoomRuntimeState` and persist queue state in `RoomStateStore` so host refresh / API crash recovery keeps any host edits intact.
   - Ensure `SpotifyMusicProvider` (paginated Spotify playlist fetch beyond 100 tracks if needed) and `LocalDemoMusicProvider` expose the playlist's searchable track catalog cleanly to the room host.
   - Add host-authorized `GameHub` methods (never exposed or broadcast to `PlayersGroup` so players cannot peek at upcoming answers!):
     - `GetHostQueueState(roomCode, hostToken)` -> returns upcoming queued items (`QueueIndex` / Round-Song label, `TrackId`, `CleanTitle`, `ArtistName`, `AlbumArtUrl`, `DurationMs`) plus searchable playlist catalog metadata (or HTTP endpoint `/api/rooms/{roomCode}/playlist-tracks` scoped to host user).
     - `ReorderUpcomingQueue(roomCode, hostToken, orderedTrackIds)` -> validates indices belong strictly to **unplayed / upcoming** slots (locking already-played & currently-playing tracks) and updates the authoritative playback queue.
     - `ReplaceQueuedTrack(roomCode, hostToken, queueIndex, replacementTrackId)` -> swaps an upcoming slot with another track from the selected playlist.
     - `AddTrackToQueue(roomCode, hostToken, trackId, insertAtIndex?)` -> adds/inserts a searched track from the playlist into upcoming slots (and updates total song/round metadata if appended or cleanly fills upcoming slots).

2. **Host Queue UI, Search & Drag-and-Drop (`Musically.Web` — `HostView.vue`):**
   - Add an **Upcoming Queue** panel on `HostView.vue` accessible in **Lobby** and **between songs/rounds** (`SongSummary` / `RoundSummary`), showing each upcoming song's position (e.g., Song # / Round #), title, artist, and album art.
   - **Click-and-Drag Reordering:**
     - Support pointer/HTML5 **click-and-drag** reordering across upcoming unlocked rows (plus keyboard move up/down buttons for accessibility) with instant optimistic visual feedback and server confirmation via `ReorderUpcomingQueue`.
   - **Swap & Search-to-Add from Playlist:**
     - Add a **Swap Track** action per upcoming row and an **Add from Playlist** search drawer/modal with live filtering by song title and artist across the room's selected playlist.
     - Selecting a track from search either swaps the targeted slot or inserts/queues it into the upcoming lineup immediately.

## Acceptance Criteria
- [ ] Host can see upcoming queued songs in Lobby and between songs/rounds; Players never receive upcoming song titles/artists over SignalR or REST.
- [ ] Click-and-drag cleanly reorders upcoming songs and persists on the server so the next `StartNextRound` / `StartNextSong` plays the new order.
- [ ] Host can search songs in the selected playlist (Demo Pack or Spotify), swap an upcoming track for another one, or add a song to the queue.
- [ ] Host page refresh or backend restart preserves the customized queue order and swapped tracks cleanly.
- [ ] Unit tests cover authorization (`HostOnly`), locking active/played slots, reordering, swapping, searching, and `RoomStateStore` queue persistence.
