# Musically.Database

Flyway migrations and local development seeds for **Musically** (PostgreSQL 17).

- `migrations/` — Versioned schema migrations (`V<N>__<slug>.sql`) deployed by `Flyway.Dockerfile` both locally and on Railway (`test` and `production`).
- `seeds/` — Local-only repeatable seed (`R__local_seed.sql`) mounted by `build/docker-compose.yaml`. Railway never mounts `seeds/`.

> **Bootstrap Note:** Currently only `V1__bootstrap.sql` (`CREATE EXTENSION IF NOT EXISTS pgcrypto;`) is present so Flyway can validate and deploy cleanly while [docs/architecture.md](../docs/architecture.md) is under review. Core game tables (`rooms`, `rounds`, `room_players`, `tracks`, `round_results`) are scheduled for **Card 002** (`V2__core_game_tables.sql`).
