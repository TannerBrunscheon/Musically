# Card 009 — Live Environment Smoke Suite & Test Walkthrough

- **Status:** `in-progress`
- **Depends On:** `004`, `005`

## Goal

Fix `.NET` OIDC Pushed Authorization Request (`invalid_scope`) compatibility with Logto on `/api/auth/login`, add an automated live smoke test runner (`scripts/smoke-test.mjs`), and publish an end-to-end interactive test list & walkthrough (`docs/testing/test-walkthrough.md`).

## Scope

1. Set `options.PushedAuthorizationBehavior = PushedAuthorizationBehavior.Disable` in `Musically.API/Auth/AuthConfiguration.cs` (with PKCE enabled) so Logto `/oidc/request` PAR does not reject `openid profile email` scopes with HTTP `500`, and guard via `PushedAuthorizationRequestEndpoint` in `Musically.Tests/ApiIntegrationTests.cs`.
2. Add `scripts/smoke-test.mjs` covering SPA `/`, `/api/health`, `/api/auth/me`, `/api/auth/login` (Logto `302` + open-redirect `400`), `401` JSON checks, CSRF `403` guard, `/api/music/providers`, `/media/{trackId}` `206 Partial Content` Range streaming, `404` traversal guards, and SignalR WebSocket `/hubs/game` `[Authorize]` enforcement.
3. Add `docs/testing/test-walkthrough.md` with step-by-step Host, Guest Player, Audio fade-to-buffer, Pause/Resume/Recovery, Guest Claim, Spotify Premium, and Admin `/api/tracks` verification checklists.

## Acceptance Criteria

- [x] `dotnet test Musically.sln -c Release` passes on `.NET 11` + Postgres 17 with PAR endpoint guard in `ApiIntegrationTests`.
- [x] Live smoke script (`node scripts/smoke-test.mjs https://musically-test.northforty.dev`) passes every check including `302 -> auth.northforty.dev/oidc/auth`.
