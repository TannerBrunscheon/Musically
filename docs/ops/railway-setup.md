# Railway Setup & Deployment Runbook

> **Production Isolation:** All agent/dev verification happens in local Docker Compose and Railway `test` (`develop`). Never mutate Railway `production` (`main`) without explicit human approval.

## Environment Matrix

| Resource | Local Compose (`docker-compose.yaml`) | Railway `test` (`develop`) | Railway `production` (`main`) |
| :--- | :--- | :--- | :--- |
| **Postgres** | `postgres:18` (`musicallydb`) | Railway `Postgres` (`postgres-ssl:18` via `.railway/railway.ts`) | Railway `Postgres` (`postgres-ssl:18`) |
| **Flyway** | `Flyway.Dockerfile` + `seeds/` | `Flyway.Dockerfile` (migrations only) | `Flyway.Dockerfile` (migrations only) |
| **API** | `http://localhost:5200` (Private behind Caddy) | Internal `http://${{API.RAILWAY_PRIVATE_DOMAIN}}:8080` | Internal private URL |
| **Web (Caddy)** | `http://localhost:8080` | `https://musically-test.northforty.dev` | TBD dedicated custom domain (`#28`; `musically.northforty.dev` in `.railway/railway.ts` is a placeholder only) |
| **Auth** | Shared Dev **Logto** | Standalone `Identity` Logto SSO (`TannerBrunscheon/Identity`) | Standalone `Identity` Logto SSO |

## Shared Logto SSO (`Identity` Project)
- **Issuer (`logto-auth`):** `https://logto-auth-production-1067af9e.up.railway.app/oidc` (or `https://auth.<domain>/oidc` once attached).
- **Admin Console (`logto-admin`):** `https://logto-admin-production-5ad6b2ca.up.railway.app`.
- Create **Traditional Web** apps per environment (`Musically Web BFF`) in Logto:
  - Redirect URI: `<web-origin>/api/auth/callback` · Post-signout: `<web-origin>/api/auth/signout-callback`
  - Configure `Logto__Authority`, `Logto__ClientId`, `Logto__ClientSecret`, and bootstrap `Auth__BootstrapAdminEmail` in Railway `API` Variables (`preserve()` keys declared in [`.railway/railway.ts`](../../.railway/railway.ts)).

## Optional Spotify App & IaC GitOps
- Add Redirect URIs `https://<test-domain>/api/music/spotify/callback` and **`http://127.0.0.1:8080/api/music/spotify/callback`** (**never** `localhost` — Spotify rejects it).
- Provisioning lives in [`.railway/railway.ts`](../../.railway/railway.ts) (`checkSuites: true` so Railway waits for GitHub CI checks on `develop`/`main` before deploying) applied by [`.github/workflows/railway-config.yml`](../../.github/workflows/railway-config.yml) (`RAILWAY_TEST_TOKEN` / `RAILWAY_PROD_TOKEN`).
- Keep `API` private (no public domain) and keep `numReplicas = 1` in v1 (`sleepApplication: false` in production or during load tests).
- **Production smoke test gate:** `.github/workflows/post-deploy-smoke.yml` runs automatically on `MusicallyGame / production` deploys once the repository variable `PROD_BASE_URL` is configured (after the dedicated production domain is acquired in `#28`). Until then, production deploy smoke runs skip cleanly with a notice.

## Automated Production Postgres Backups
Railway's IaC schema does not expose backup schedules on `postgres(...)`, so scheduled backups are configured via **Railway Volume Backups** in the dashboard:
1. Open the Railway **Musically** project → **production** environment → **Postgres** service → **Volume** → **Backups**.
2. Enable **Daily** (and **Weekly** if desired) scheduled backups with retention matching production recovery needs (recommended: 7 daily, 4 weekly).
3. To restore: select a backup snapshot in **Volume → Backups → Restore**, verify `API` `/api/health` returns `"database":"connected"`, and run `node scripts/smoke-test.mjs <PROD_BASE_URL>`.
4. Note: local Docker Compose volumes initialized on PostgreSQL 19 require a one-time `docker compose -f infra/docker/docker-compose.yaml down -v` when switching to `postgres:18`.
