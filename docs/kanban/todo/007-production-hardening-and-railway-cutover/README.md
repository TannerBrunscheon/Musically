# Card 007 — Production Hardening & Railway Cutover

- **Status:** `todo`
- **Depends On:** `006`

## Goal

Prepare Musically for public Railway `production` operation with defensive limits, room cleanup, observability, and full `test` QA sign-off.

## Scope

1. **Abuse & Resource Protection:**
   * Rate-limit `CreateRoom`, `JoinRoomAsPlayer`, and `SubmitGuess` per IP / session.
   * Background TTL eviction for idle/finished rooms in memory and PostgreSQL.
2. **Observability:**
   * Structured logging (active rooms, connected WebSockets, `Channel<RoundSolveEvent>` depth, failover events) without leaking tokens.
3. **Railway `test` Full QA Sign-Off & `production` Cutover:**
   * Verify desktop + iOS Safari + Android Chrome gameplay on Railway `test`.
   * Cut over `production` via `.github/workflows/railway-config.yml` (`plan-prod` -> `apply-prod` with `RAILWAY_PROD_TOKEN` and `confirm-destructive: false`; `.railway/railway.ts` already sets `branch: "main"` and `sleepApplication: false` for `production`), verify Postgres backups and Cloudflare R2 media URLs, and register the `production` `Musically Web BFF` app in `Identity` Logto Console.
   * User-controlled PR merge `develop` -> `main`.

## Acceptance Criteria

- [ ] Idle rooms are cleaned up automatically without memory leaks over multi-hour runs.
- [ ] Railway `test` QA checklist passes cleanly across desktop and mobile devices.
- [ ] `develop` -> `main` release PR merged by repository owner.
