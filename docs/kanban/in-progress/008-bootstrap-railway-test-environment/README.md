# Card 008 — Bootstrap Railway `test` Environment via GitOps

- **Status:** `in-progress`
- **Depends On:** `001`

## Goal
Trigger `.github/workflows/railway-config.yml` (`plan-test` -> `apply-test`) against **`develop`** to provision the empty Railway **`Musically`** `test` environment (`Postgres`, `Flyway`, `API`, `Web`), set `FLYWAY_CONNECT_RETRIES=10`, and use `start: "flyway migrate"` so Railway launches the `flyway` binary cleanly instead of looking for a `migrate` executable.

## Checklist
1. Create an empty **`Musically`** project in Railway (`test` + `production` environments).
2. Add **`RAILWAY_TEST_TOKEN`** and **`RAILWAY_PROD_TOKEN`** in `TannerBrunscheon/Musically` GitHub Actions Secrets.
3. Re-run **`Railway Config IaC / plan-test`** on the PR to `develop`, confirm the plan provisions `Postgres`, `Flyway`, `API`, and `Web`, and merge to `develop` to deploy `test`.
4. Generate a Railway public domain on **`Web`** (port `8080`, keeping `API` private-only), redeploy `API` once so `Cors__AllowedOrigins__0` resolves, and confirm `/api/health` returns `Database: connected`.
