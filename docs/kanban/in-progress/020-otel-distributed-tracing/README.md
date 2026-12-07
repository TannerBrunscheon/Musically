# Card 020: OpenTelemetry Distributed Tracing on Railway (`test`)

- **Status:** `in-progress`
- **Depends On:** `002`, `005`

## Goal
Instrument all application-code services in Railway `test` (`API` and `Web`) to export OpenTelemetry traces to Railway's OTLP receiver with full W3C `traceparent` propagation and client span coverage (`Npgsql` / `HttpClient`).

## Scope
1. **API (`Musically.API`, `.NET 11`):**
   - Install `OpenTelemetry.Extensions.Hosting`, `OpenTelemetry.Instrumentation.AspNetCore`, `OpenTelemetry.Instrumentation.Http`, `OpenTelemetry.Exporter.OpenTelemetryProtocol`, and `Npgsql.OpenTelemetry`.
   - Configure `AddOpenTelemetry().WithTracing(...)` in `Program.cs` reading `OTEL_EXPORTER_OTLP_*` and `OTEL_SERVICE_NAME` exclusively from environment variables (`OTEL_METRICS_EXPORTER=none`, `OTEL_LOGS_EXPORTER=none` set on Railway).
   - Verify DB (`NpgsqlDataSource` used by `Dapper`, ADO.NET commands/batches, `PostgresXmlRepository`, and `PostgreSignalR`) and HTTP (`SpotifyMusicProvider` `HttpClient` + `OpenIdConnect` backchannel) client spans join incoming `traceparent` server traces.
2. **Web (`build/Dockerfiles/Caddyfile`, `caddy:2-alpine`):**
   - Enable Caddy's native `tracing` directive on `:{$PORT:8080}` so incoming public requests produce a `SERVER` span and propagate W3C `traceparent` across `reverse_proxy` to `API`, using Railway-injected `OTEL_*` variables.
3. **Flyway (`build/Dockerfiles/Flyway.Dockerfile`):**
   - Pure third-party `flyway/flyway:13-alpine` migration image with SQL files only — skipped for code instrumentation after enabling Railway service tracing setting.

## Acceptance Criteria
- [x] `Musically.API` exports ASP.NET Core `SERVER`, `HttpClient` `CLIENT`, and `Npgsql` `CLIENT` spans under a unified `traceparent` TraceId.
- [x] `Web` (`Caddyfile`) enables native OTLP `tracing` and forwards `traceparent` to internal `API`.
- [ ] Live Railway `test` trace and `get-tracing-coverage` confirm `"service"` spans and PostgreSQL client spans under `API` and `Web`.
