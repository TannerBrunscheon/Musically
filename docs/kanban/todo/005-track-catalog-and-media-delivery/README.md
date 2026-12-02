# Card 005 — Track Catalog & Media Delivery

- **Status:** `todo`
- **Depends On:** `002`

## Goal

Provide reliable HTTP Range MP3 audio delivery to Host clients for PoC local testing and Railway production (via Cloudflare R2 / S3), with strict Admin-only catalog protection.

## Scope

1. **PoC Static Media Delivery:**
   * Serve local/sample MP3 clips at `/media/{trackId}` with `EnableRangeProcessing: true` so HTML5 `<audio>` seeking (`HostLastKnownAudioOffsetMs`) works cleanly.
   * Verify Caddy `/media/*` proxy preserves `Range` / `206 Partial Content` headers without response compression (`encode` excluded from `/media/*`).
2. **Track Catalog Seed & Admin Management:**
   * Seed sample royalty-free / test tracks in `R__local_seed.sql`.
   * Protect **both** catalog listing (`GET /api/tracks`) and write endpoints (`POST`/`PATCH`/`DELETE /api/tracks`) with Logto OIDC BFF cookie auth + `users.is_admin = true` (`403 Forbidden` for non-admins so Players cannot dump the track list).
   * Pre-compute and validate `clean_title` using `TitleSanitizer` on track insertion.
3. **Cloudflare R2 / S3 Storage Adapter:**
   * Configurable `Media:Provider` (`Local` vs `R2`) returning signed or public CDN MP3 URLs in `LoadTrack` so Railway API containers stay stateless and lightweight.

## Acceptance Criteria

- [ ] Host `<audio>` receives `206 Partial Content` and seeks cleanly to arbitrary timestamps on reconnect.
- [ ] Track titles with `(feat. ...)`, `[Remastered]`, `- Radio Edit` sanitize deterministically without corrupting normal words (`Oliver's Army`).
- [ ] Non-admin callers receive `403 Forbidden` on `/api/tracks`, and Player clients never receive `audioUrl` in any SignalR event or `FullStateSync`.
