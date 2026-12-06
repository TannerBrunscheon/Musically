# Card 011 — Browser Audio Unlock & MPEG-1 MP3 Compatibility

- **Status:** `in-progress`
- **Depends On:** `004`, `005`

## Goal

Fix HTML5 `<audio>` `NotSupportedError` (`The media resource indicated by the src attribute or assigned media provider object was not suitable.`) observed in Firefox when clicking **Enable Audio / Start** and ensure demo MP3 files use standard `44.1 kHz` MPEG-1 Layer III framing.

## Scope

1. Replace the 0-sample `SILENT_WAV_DATA_URI` (`data\x00\x00\x00\x00`) in `Musically.Web/src/audio/HostAudioPlayer.ts` with a valid 10 ms (`44.1 kHz`, 16-bit mono, `882` audio bytes) PCM WAV data URI (and rethrow strictly on autoplay denial rather than silent-probe codec quirks).
2. Re-encode the 5 bundled demo `.mp3` files (`Musically.API/Media/00000000-0000-4000-8000-000000000001..00005.mp3`) at `44.1 kHz` (`96 kbps`, MPEG-1 Layer III) so every desktop and mobile browser decodes them uniformly.
3. Add regression coverage in `Musically.Web/src/__tests__/core.spec.ts` verifying non-empty WAV data payload and `NotAllowedError` propagation.
4. Migrate `SpotifyMusicProvider` playlist item fetching from deprecated `/v1/playlists/{id}/tracks` (`403` in Spotify Feb 2026 Development Mode) to `/v1/playlists/{id}/items` (`item` + `track` fallback, `items.total` + `tracks.total` fallback, and actionable `spotify_playlist_forbidden` guidance).

## Acceptance Criteria

- [ ] `Musically.Web` `lint:oxlint`, `vitest run`, and `vite build` pass.
- [ ] `Build` CI (`dotnet`, `web`, `compose-smoke`) and `Post-Deploy Smoke (Test)` pass, and Firefox Host **Enable Audio / Start** plays demo MP3 tracks smoothly.
