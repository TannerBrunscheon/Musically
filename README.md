# Musically

[![Build](https://github.com/TannerBrunscheon/Musically/actions/workflows/build.yml/badge.svg?branch=develop)](https://github.com/TannerBrunscheon/Musically/actions/workflows/build.yml)
[![Post-Deploy Smoke (Test)](https://github.com/TannerBrunscheon/Musically/actions/workflows/post-deploy-smoke.yml/badge.svg?branch=develop)](https://github.com/TannerBrunscheon/Musically/actions/workflows/post-deploy-smoke.yml)
[![Railway Config IaC](https://github.com/TannerBrunscheon/Musically/actions/workflows/railway-config.yml/badge.svg?branch=develop)](https://github.com/TannerBrunscheon/Musically/actions/workflows/railway-config.yml)
[![.NET 11](https://img.shields.io/badge/.NET-11-512BD4?logo=dotnet)](Musically.API/Musically.API.csproj)
[![Vue 3](https://img.shields.io/badge/Vue-3-4FC08D?logo=vuedotjs&logoColor=white)](Musically.Web/package.json)
[![PostgreSQL 17](https://img.shields.io/badge/PostgreSQL-17-4169E1?logo=postgresql&logoColor=white)](Musically.Database/README.md)
[![Live Test](https://img.shields.io/badge/test-musically--test.northforty.dev-2ea44f)](https://musically-test.northforty.dev)

Monorepo for **Musically** — a real-time, multiplayer, host-led musical Wheel-of-Fortune trivia game built on `.NET 11`, `ASP.NET Core SignalR`, `PostgreSignalR`, `PostgreSQL 17`, `Flyway 13`, and `Vue 3`, hosted on Railway.

> **Current Status:** Live on `develop` (`https://musically-test.northforty.dev`) with Host & Guest Player SignalR rooms, progressive dual-target reveals, Logto OIDC BFF, demo `/media/{trackId}` range streaming, Spotify Premium playlists, automated demo runner & load tests, unique guest names, paginated lobbies, and OpenTelemetry tracing (`#22`–`#41` in [GitHub Issues](https://github.com/TannerBrunscheon/Musically/issues)).

## Repository Layout

- `Musically.API/` — `.NET 11` Web API & SignalR Hub (`Controllers/`, `GameHub`, and room engine)
- `Musically.Tests/` — `xUnit` test project for pure domain logic & invariants
- `Musically.Web/` — `Vue 3 + TypeScript + Vite + Pinia + Bootstrap 5` SPA (served via `Caddy 2`)
- `Musically.Database/` — `PostgreSQL 17` Flyway migrations (`migrations/`) and local-only seeds (`seeds/`)
- `build/` — Dockerfiles (`API`, `Web` + `Caddyfile`, `Flyway`) and `docker-compose.yaml` (Railway infra is defined in [`.railway/railway.ts`](.railway/railway.ts) and applied via GitHub Actions)
- `docs/` — [Documentation Hub](docs/README.md), [Requirements](docs/requirements.md), [Architecture](docs/architecture.md), [SignalR Contract](docs/signalr-contract.md), [Implementation Plan](docs/implementation-plan.md), and [Deployment Guides](docs/deployment/railway-setup.md) (active work & proposals live in [GitHub Issues](https://github.com/TannerBrunscheon/Musically/issues))

## Branching Workflow

* **`develop`** (default branch) — integration branch deployed to Railway `test`.
* **`main`** — production release branch deployed to Railway `production` (currently empty via root commit while Card `001` is under PR review).

## Quick Start (Local Development)

```bash
# Full stack (Postgres 17 + Flyway + API on :5200 + Caddy Web on :8080)
docker compose -f build/docker-compose.yaml up --build

# Smoke test local Docker Compose or live test environment
node scripts/smoke-test.mjs http://127.0.0.1:8080 --allow-unconfigured-auth
node scripts/smoke-test.mjs https://musically-test.northforty.dev
```

Or run services individually for fast hot-reload:

```bash
# Backend API (.NET 11)
dotnet watch --project Musically.API

# Backend Tests
dotnet test Musically.sln

# Frontend Web (Vue 3 + Vite)
cd Musically.Web
npm ci
npm run dev
```
