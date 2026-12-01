# build

Contains Dockerfiles, local Compose orchestration, and Railway Config-as-Code manifests for **Musically**.

- `Dockerfiles/` — multi-stage container builds for `API` (`.NET 10`), `Web` (`Vue 3 + Caddy 2`), and `Flyway` (`Flyway 13`).
- `Railway/` — service manifests (`api.railway.json`, `web.railway.json`, `flyway.railway.json`) wired to `/build/Railway/<service>.railway.json` in Railway.
- `docker-compose.yaml` — local full-stack environment (`postgres:17` + `flyway` + `api` + `web`).
