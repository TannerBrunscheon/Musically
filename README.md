# Musically

[![Build](https://github.com/TannerBrunscheon/Musically/actions/workflows/build.yml/badge.svg?branch=develop)](https://github.com/TannerBrunscheon/Musically/actions/workflows/build.yml)
[![E2E (Playwright)](https://github.com/TannerBrunscheon/Musically/actions/workflows/e2e.yml/badge.svg?branch=develop)](https://github.com/TannerBrunscheon/Musically/actions/workflows/e2e.yml)
[![Post-Deploy Smoke (Test)](https://github.com/TannerBrunscheon/Musically/actions/workflows/post-deploy-smoke.yml/badge.svg?branch=develop)](https://github.com/TannerBrunscheon/Musically/actions/workflows/post-deploy-smoke.yml)
[![Railway Config IaC](https://github.com/TannerBrunscheon/Musically/actions/workflows/railway-config.yml/badge.svg?branch=develop)](https://github.com/TannerBrunscheon/Musically/actions/workflows/railway-config.yml)
[![.NET 11](https://img.shields.io/badge/.NET-11-512BD4?logo=dotnet)](Musically.API/Musically.API.csproj)
[![Vue 3](https://img.shields.io/badge/Vue-3-4FC08D?logo=vuedotjs&logoColor=white)](Musically.Web/package.json)
[![PostgreSQL 19](https://img.shields.io/badge/PostgreSQL-19-4169E1?logo=postgresql&logoColor=white)](Musically.Database/README.md)
[![Live Test](https://img.shields.io/badge/test-musically--test.northforty.dev-2ea44f)](https://musically-test.northforty.dev)

Monorepo for **Musically** — a real-time, multiplayer, host-led musical Wheel-of-Fortune trivia game built on `.NET 11`, **Microsoft Orleans** (`IRoomGrain` actor runtime), `ASP.NET Core SignalR`, `PostgreSignalR`, `PostgreSQL 19`, `Flyway 13`, and `Vue 3`, hosted on Railway.

> **Current Status:** Live on `develop` (`https://musically-test.northforty.dev`) with Host Admin Console (`Tonight's Show`, `Game Rules` with progressive disclosure & live scoring/reveal previews, `Show Controls`), Guest-first Player UI, silent read-only **Stage Display** (`/stage`), multi-round `Game -> GameRound -> Song` progression, **Teams Mode**, **Theme Rounds**, **Drink Raffles**, **Weekly Leagues & Seasons**, **Room Chat** with Anti-Spoiler filter, **Game Tape Replay** (`/replay`), event-sourced Orleans `RoomGrain` state, Logto OIDC BFF, demo `/media/{trackId}` & Spotify Premium playback, Club Pop design system, Playwright E2E suite, and OpenTelemetry tracing. Tracked on the **[GitHub Issue Board](https://github.com/TannerBrunscheon/Musically/issues)** and managed with **Library-First Engineering (LFE)**.

## Repository Layout

- `Musically.API/` — `.NET 11` Web API, SignalR Hub (`Controllers/`, `GameHub`), event-sourced Orleans `RoomGrain` actor runtime, and room engine
- `Musically.Tests/` — `xUnit` test project for pure domain logic & Postgres integration
- `Musically.Web/` — `Vue 3 + TypeScript + Vite + Pinia + Tailwind CSS v4 + @lucide/vue` SPA (served via `Caddy 2`)
- `Musically.Database/` — `PostgreSQL 19` Flyway migrations (`migrations/`) and local-only seeds (`seeds/`)
- `infra/docker/` — Dockerfiles (`API`, `Web` + `Caddyfile`, `Flyway`) and `docker-compose.yaml` (Railway infra in [`.railway/railway.ts`](.railway/railway.ts))
- `docs/` & `.agents/plans/` — LFE [Documentation Library](docs/README.md), [Domain Knowledge](docs/domain/domain-knowledge.md), [SignalR Hub](docs/domain/signalr-hub.md), [Architecture & ADRs](docs/architecture/README.md), [Ops Runbooks](docs/ops/README.md), and [Agent Guide](.agents/GUIDE.md)

## Branching Workflow

* **`develop`** (default branch) — integration branch deployed to Railway `test`. PRs include `Refs #<issue>` (issues move to `In review`).
* **`main`** — production release branch deployed to Railway `production`. PRs from `develop` include `Closes #<issue>` (issues move to `Done`).

## Quick Start (Local Development)

```bash
# Full stack (Postgres 19 + Flyway + API on :5200 + Caddy Web on :8080)
docker compose -f infra/docker/docker-compose.yaml up --build

# Smoke test local Docker Compose or live test environment
node scripts/smoke-test.mjs http://127.0.0.1:8080 --allow-unconfigured-auth
node scripts/smoke-test.mjs https://musically-test.northforty.dev
```

Or run services individually for fast hot-reload:

```bash
dotnet watch --project Musically.API
dotnet test Musically.sln
npm --prefix Musically.Web run dev
npm --prefix Musically.Web test -- --run
npm --prefix Musically.Web run test:e2e # requires local stack w/ ENABLE_DEV_LOGIN=true
```
