# Musically — Application Walkthrough & Interactive Test List

Use this guide alongside the automated smoke test ([`scripts/smoke-test.mjs`](../../scripts/smoke-test.mjs)) to test **Musically** end-to-end on Railway `test` (`https://musically-test.northforty.dev`) or local Docker Compose (`http://localhost:8080`).

---

## 1. Automated Live Smoke Suite

Run the built-in Node smoke test against any deployed or local environment:

```bash
# Against Railway test:
node scripts/smoke-test.mjs https://musically-test.northforty.dev

# Against local Docker Compose (add --allow-unconfigured-auth if Logto keys aren't set locally):
node scripts/smoke-test.mjs http://127.0.0.1:8080 --allow-unconfigured-auth
```

This verifies:
* Vue 3 SPA (`/`), `/api/health` (`connected` Postgres), `/api/auth/me`
* Logto OIDC redirect (`GET /api/auth/login?returnUrl=/host` → `302` to Logto `/oidc/auth`) & Open Redirect rejection (`400`)
* Unauthenticated `401 JSON` on `/api/profile/*`, `/api/tracks`, and `/api/music/spotify/*`
* CSRF enforcement (`403 csrf_validation_failed` on mutating calls missing `X-Requested-With`)
* Provider catalog (`/api/music/providers`), `/media/{trackId}` `206 Partial Content` Range streaming, and `404` on unknown/traversal paths
* Direct SignalR WebSocket handshake (`skipNegotiation: true`, `WebSockets`) + `[Authorize]` rejection on anonymous `CreateRoom`

---

## 2. Full End-to-End Application Walkthrough (Human QA Checklist)

### Phase A — Landing, Sign-In & First Admin Bootstrap
1. Open **`https://musically-test.northforty.dev`** in Browser Window 1 (Host).
2. Click **Sign In** (Logto BFF).
   * [ ] Redirects cleanly to `https://auth.northforty.dev/...` without errors.
   * [ ] Sign up / sign in with your email (matching `Auth__BootstrapAdminEmail` if you want admin permissions).
   * [ ] Returns to Musically with your name in the navbar (`Sign Out` + `Profile` visible).
   * [ ] DevTools Application → Cookies shows **`musically.auth`** (`HttpOnly`) and **zero** JWTs in `localStorage`/`sessionStorage`.

### Phase B — Host Room Creation & Guest Join (Demo MP3 Pack)
1. Click **Host a Game** (`/host`).
2. Leave **Music Source** on **Built-in Demo Pack**, set **Total Rounds** to `5`, optionally toggle **Auto-advance after Round Summary**, and click **Create Room**.
   * [ ] Displays uppercase Room Code, copyable `/play/{CODE}` link, and scannable QR code.
3. Open the `/play/{CODE}` link in an **Incognito Window or phone browser** (Player — do **not** sign in).
4. Enter a display name and click **Join Game**.
   * [ ] Joins immediately with zero login wall.
   * [ ] Host lobby counter increments (`1 active player`) and shows Player in the lobby roster.

### Phase C — Live Round Playback, Progressive Reveals & Guessing
1. On the Host screen, click **Enable Audio / Start** (user gesture unlocks Web Audio / `<audio>`).
2. Click **Start Round 1**.
   * [ ] Host status briefly shows `Buffering Audio`, loads `/media/00000000-0000-4000-8000-00000000000x` from `startOffsetMs = 0` (`60s` countdown), and begins playing audio through Host speakers.
   * [ ] Both Host & Player transition to `Playing`, displaying both **Song Title** and **Artist** reveal boards (`_ _ _ ...` with spaces, `'`, `.`, `&`, `$` revealed immediately).
   * [ ] **0–8 s:** Zero new letters appear (pure listening window).
   * [ ] **8–48 s:** Single letters reveal progressively from the combined Title + Artist bag (~half in Title, half in Artist, mixed randomly).
3. On the Player browser, submit an **incorrect guess** (e.g. `wrong answer`).
   * [ ] Shows rejection feedback and `1,000 ms` visual cooldown countdown before next submission.
4. Once `1,000 ms` elapses, submit either the **Artist** OR the **Song Title** first (try lowercase, extra/missing spaces, or omitting leading `"The "`):
   * *Demo Pack Answers (`Title` — `Artist`):*
     * `Midnight Skyline` — `Sample Quartet`
     * `Golden Hour Drive` — `The Neon Pines`
     * `Electric Harbor` — `harborline`
     * `Paper Lanterns` — `glass & cedar`
     * `Starlight Boulevard` — `Echo Valley`
   * [ ] Player immediately sees `GuessAccepted` (`+points` for that part), that board turns solved, and the guess box stays open with a prompt for the remaining unsolved part.
   * [ ] Host sees each solve (`Title` / `Artist`) appear in the live solve feed (`PlayerSolvedNotification`).
   * [ ] Submitting the remaining part completes both and ends the round early when all active players have solved both!

### Phase D — Round Summary, Audio Fade-to-Buffer & Auto-Advance
1. Observe **Round Summary (`RoundSummary`)** after Round 1 ends:
   * [ ] Demo track **continues playing** cleanly in the background while the unedited song title, artist, personal round outcome, and Top 15 cumulative standings render.
2. Click **Next Round** on Host:
   * [ ] Audio performs a quick clean fade-out (`~700 ms`) into the next track's `LoadTrack` / `Buffering` without popping or overlapping.
3. Toggle **Auto-advance after Round Summary** ON (e.g. `5s` delay) via Host controls:
   * [ ] Countdown ticks down after Round 2 ends and advances automatically into Round 3 (or click **Next Round** early without double-starting).

### Phase E — Pause/Resume & Hard-Refresh Recovery
1. Mid-round during Round 3:
   * **Player hard refresh:** Reload the Player browser tab (`Ctrl+R` / `F5`).
     * [ ] Automatically reconnects, restores revealed mask, timer, cumulative score, and personal solved state via `FullStateSync`.
   * **Host hard refresh:** Reload the Host browser tab (`Ctrl+R` / `F5`) — or clear `sessionStorage` to test `RecoverHostToken`.
     * [ ] Reclaims host control cleanly; round enters `Paused` (`RoundPaused` banner on Player, guesses rejected while paused).
     * [ ] Host clicks **Click to Resume Audio** → audio seeks near `HostLastKnownAudioOffsetMs` and emits `ResumePlayback`, unpausing the round without wiping the board!

### Phase F — Final Podium (`Finished`) & Guest Stat Claiming
1. Finish remaining rounds (or click **Finish Game** in Round Summary).
   * [ ] Final Game Summary displays Top-3 podium, Final Top 15 leaderboard, and Player's personal game recap (`final rank`, `total score`, `rounds solved`, `average solve time`).
   * [ ] Audio stops cleanly on game end.
2. On the Guest Player browser, click **Sign In & Claim These Stats** (or go to `/profile` after signing in):
   * [ ] Signs in via Logto BFF and invokes `POST /api/profile/claim-guest`.
   * [ ] `/profile` displays your claimed lifetime `Games Played`, `Rounds Solved`, `Total Points`, and `Average Solve Speed`, and lets you edit your display name (`PATCH /api/profile/me`).

### Phase G — Spotify Premium Host Flow *(Requires Spotify Developer Dashboard App + Spotify Premium)*
1. On `/host`, switch **Music Source** to **Spotify Premium** (use a desktop Chrome/Edge/Firefox browser with Widevine DRM enabled; note Safari/iOS mobile cannot host Spotify Web Playback SDK).
2. Click **Connect Spotify Premium**:
   * [ ] Redirects to Spotify consent (`streaming`, `playlist-read-private`, etc.) and returns to `/host?spotifyConnected=1`.
   * [ ] Note: for **local** testing, always browse on **`http://127.0.0.1:8080/host`** (Spotify rejects `localhost` redirect URIs).
3. Select one of your playlists from the **Playlist** dropdown and create a room:
   * [ ] Host browser initializes **Spotify Web Playback SDK**, loads `spotify:track:...` at `startOffsetMs`, confirms `ConfirmPlaybackStarted`, sends `2,000 ms` `SyncPlaybackTime` heartbeats, fades cleanly between tracks, and plays strictly tracks from that playlist (even after refresh/recovery).
   * [ ] Guest Player plays cleanly on any browser/phone with **no Spotify account** and never sees `spotify:track:...` URIs or tokens in DevTools WS frames.

### Phase H — Admin Catalog Guard (`/api/tracks`)
1. From an authenticated **non-admin** browser DevTools console (or `curl`), request `/api/tracks`:
   * [ ] Returns `403 Forbidden` (`error: "forbidden"`).
2. From the **admin** session (`is_admin = true` via `Auth__BootstrapAdminEmail`), test `GET /api/tracks` (returns demo + imported tracks) and `POST /api/tracks` (with `Origin` + `X-Requested-With: fetch` headers):
   * [ ] Creates track with auto-sanitized `cleanTitle` (`TitleSanitizer` preserves `feat.` and titles like `Oliver's Army`).
