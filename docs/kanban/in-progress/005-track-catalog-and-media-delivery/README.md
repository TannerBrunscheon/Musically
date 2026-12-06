# Card 005 — Pluggable Music Providers (Demo Seeds & Native Spotify Premium)

- **Status:** `in-progress`
- **Depends On:** `002`

## Goal

Implement a clean, pluggable `IMusicProvider` architecture starting with a built-in royalty-free demo MP3 pack (`local`) and native **Spotify Premium** Host playback (`spotify` via Web Playback SDK), making future providers (`apple_music`, `itunes`, `deezer`, `r2`, `local_folder`) drop-in.

## Scope

1. **Pluggable `IMusicProvider` Abstraction (`Musically.API/Music/`):**
   * Define `IMusicProvider` (`ProviderType`, `ResolvePlaylistTracksAsync`, `ResolvePlaybackAsync`) cleanly decoupled from `GameHub`, `RoomTickHostedService`, and Player views.
2. **Default Built-In Demo Seeds (`LocalDemoMusicProvider`):**
   * Include a curated pack of royalty-free/public-domain MP3s served at `/media/{trackId}` with `EnableRangeProcessing: true` (`Caddyfile` excludes `encode` on `/media/*` so HTTP `206 Partial Content` seeks work cleanly).
   * Seed the demo pack in `Musically.Database/seeds/R__local_seed.sql` (and optionally a safe idempotent migration/importer for `test`).
3. **Native Spotify Premium Host Integration (`SpotifyMusicProvider`):**
   * Implement `GET /api/music/providers`, `/api/music/spotify/connect`, `/api/music/spotify/callback` (noting Spotify's **`127.0.0.1` loopback requirement** in local dev—no `localhost`), `DELETE /api/music/spotify/disconnect`, `GET /api/music/spotify/token`, and `GET /api/music/spotify/playlists`.
   * Request scopes: `streaming user-read-email user-read-private playlist-read-private playlist-read-collaborative user-modify-playback-state`.
   * Encrypt Spotify refresh tokens at rest in `user_music_connections.encrypted_refresh_token` via ASP.NET Core `IDataProtector` (backed by `data_protection_keys`).
   * Sanitize imported playlist track titles with `TitleSanitizer` (`Oliver's Army` safe).
4. **Admin Track Catalog (`/api/tracks`):**
   * Protect **both** catalog listing (`GET /api/tracks`) and write endpoints (`POST`/`PATCH`/`DELETE /api/tracks`) with Logto OIDC BFF cookie auth + `users.is_admin = true` (`403 Forbidden` for non-admins so Players cannot dump the track list).

## Acceptance Criteria

- [x] Demo `local` tracks stream via `/media/{trackId}` with `206 Partial Content` HTTP Range support and play immediately with zero external accounts.
- [ ] A Host with Spotify Premium can connect their account, select a playlist, and play tracks cleanly through `LoadTrack("spotify", "spotify:track:...", startOffsetMs, durationMs)`. *(Hardened `SpotifyWebPlaybackPlayer` against `404 Device not found` via `activateElement()`, playback transfer + 404 backoff retries, and forced SDK reconnect on stale devices/Resume click; awaiting live Spotify Developer app credentials in environment.)*
- [x] `user_music_connections.encrypted_refresh_token` is encrypted via `IDataProtector`, and Player clients never receive `playbackUri` or Spotify tokens in any SignalR message.
- [x] Non-admin callers receive `403 Forbidden` on `/api/tracks`, and adding a mock `IMusicProvider` requires zero changes to `GameHub` or `RoomTickHostedService`.
