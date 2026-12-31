# Railway Setup & Deployment Runbook

> **Production Isolation:** All agent/dev verification happens in local Docker Compose and Railway `test` (`develop`). Never mutate Railway `production` (`main`) without explicit human approval.

## Environment Matrix

| Resource | Local Compose (`docker-compose.yaml`) | Railway `test` (`develop`) | Railway `production` (`main`) |
| :--- | :--- | :--- | :--- |
| **Postgres** | `postgres:19` (`musicallydb`) | Railway `Postgres` (`.railway/railway.ts`) | Railway `Postgres` |
| **Flyway** | `Flyway.Dockerfile` + `seeds/` | `Flyway.Dockerfile` (migrations only) | `Flyway.Dockerfile` (migrations only) |
| **API** | `http://localhost:5200` (Private behind Caddy) | Internal `http://${{API.RAILWAY_PRIVATE_DOMAIN}}:8080` | Internal private URL |
| **Web (Caddy)** | `http://localhost:8080` | `https://musically-test.northforty.dev` | Public Railway / custom HTTPS domain |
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
