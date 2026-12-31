# infra/docker

Contains Dockerfiles and local Compose orchestration for **Musically**.

- `Dockerfiles/` — multi-stage container builds for `API` (`.NET 11`), `Web` (`Vue 3 + Caddy 2`), and `Flyway` (`Flyway 13`).
- `docker-compose.yaml` — local full-stack environment (`postgres:18` + `flyway` + `api` + `web`).
- Railway infrastructure (`Postgres`, `Flyway`, `API`, `Web`) is declared in [`../../.railway/railway.ts`](../../.railway/railway.ts) and applied via [`.github/workflows/railway-config.yml`](../../.github/workflows/railway-config.yml).
