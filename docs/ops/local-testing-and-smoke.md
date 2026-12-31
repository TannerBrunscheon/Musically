# Local Testing, Smoke Suite & QA Checklist

## Automated Live Smoke Suite
Run [`scripts/smoke-test.mjs`](../../scripts/smoke-test.mjs) against Compose or Railway `test`:
```bash
node scripts/smoke-test.mjs https://musically-test.northforty.dev
node scripts/smoke-test.mjs http://127.0.0.1:8080 --allow-unconfigured-auth
```
Verifies SPA routes, `/api/health`, `/api/auth/{me,login}` open-redirect guard, `401` JSON on unauthenticated API routes, `403 csrf_validation_failed`, `/api/music/providers`, HTTP `206` `/media/{trackId}`, WebSocket handshake (`skipNegotiation: true`), and `[Authorize]` on anonymous `CreateGameRoom`.

## Manual QA Sign-Off Flow
1. **Sign-In & Cookie BFF:** Log in via Logto (`/host`); verify `HttpOnly` `musically.auth` cookie and zero browser JWTs.
2. **Host & Guest Join:** Create room (Demo Pack or Spotify on `http://127.0.0.1:8080` locally); join incognito via `/play/{CODE}` without signing in; verify paginated Host lobby roster.
3. **Live Play & Reveals:** Start round after Host audio unlock gesture. Verify `Buffering` → `Playing`, 0–8s silent window, 8–48s mixed Title+Artist reveals, 1,000ms wrong-guess cooldown, independent Title/Artist solves (`Oliver's Army` / `'The '` / lowercase tolerance), and fade-to-buffer transitions.
4. **Demo Answers (`local` pack):** `Midnight Skyline` / `Sample Quartet`; `Golden Hour Drive` / `The Neon Pines`; `Electric Harbor` / `harborline`; `Paper Lanterns` / `glass & cedar`; `Starlight Boulevard` / `Echo Valley`.
5. **Hard-Refresh Recovery:** Refresh Player (`FullStateSync` restores mask/score) and Host (`RecoverHostToken` + `Paused` → click **Resume Audio** without wiping board).
6. **Summary & Guest Claim:** Verify uncapped dual leaderboards (`GetRoomScoreboards`), chunked Host reveal, Top-3 podium on `Finished`, and guest `Sign In & Claim These Stats`.
7. **Admin Catalog (`/api/tracks`):** Non-admin gets `403`; admin reads & adds auto-sanitized tracks.
8. **Load Harness:** `bash scripts/run-loadtest.sh` (or `.github/workflows/loadtest-runner-stack.yml`) for 20 Hosts x 2,000 Players + SIGKILL recovery.
