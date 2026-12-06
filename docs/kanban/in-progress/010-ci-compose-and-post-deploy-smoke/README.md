# Card 010 — Automated Compose & Post-Deploy Smoke + README Badges

- **Status:** `in-progress`
- **Depends On:** `009`

## Goal

Run the full-stack smoke suite automatically on PR builds (`docker-compose.yaml`) and after every `develop` deploy (`post-deploy-smoke.yml`), and display live workflow & stack badges on `README.md`.

## Scope

1. Add optional `CommitSha` (populated from `RAILWAY_GIT_COMMIT_SHA`) to `HealthStatusResponse` / `GET /api/health` (`Musically.API/Health/HealthStatusBuilder.cs`) so post-deploy checks can verify when Railway has finished rolling out the newly merged commit.
2. Add a `compose-smoke` job to `.github/workflows/build.yml` booting `build/docker-compose.yaml` and executing `node scripts/smoke-test.mjs http://127.0.0.1:8080 --allow-unconfigured-auth` on every code PR/push.
3. Add `.github/workflows/post-deploy-smoke.yml` (`push` to `develop` + `workflow_dispatch`) waiting cleanly for Railway `test` rollout (`commitSha === github.sha` when API files change) and running `node scripts/smoke-test.mjs https://musically-test.northforty.dev`.
4. Add CI, post-deploy smoke, Railway IaC, `.NET 11`, `Vue 3`, `PostgreSQL 17`, and Live Test badges to `README.md` alongside updated status/testing links.
5. Trust Railway's `100.64.0.0/10` CGNAT edge proxy range in `build/Dockerfiles/Caddyfile` so `X-Forwarded-Proto: https` is preserved for Logto `redirect_uri` generation, and assert exact `redirect_uri` scheme/host matching in `scripts/smoke-test.mjs`.

## Acceptance Criteria

- [ ] `Build` PR checks pass (including the new `compose-smoke` full-stack Docker Compose run).
- [ ] `Post-Deploy Smoke (Test)` runs automatically after merging into `develop` and reports green on the `README.md` badge.
