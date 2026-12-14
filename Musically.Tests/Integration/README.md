# Shelf Index: `Musically.Tests/Integration`

## Directory Mission
HTTP, SignalR WebSocket, Logto OIDC BFF, CSRF/CSWSH, profile/guest-claim, and OpenTelemetry end-to-end integration tests split cleanly by endpoint/feature area (`ApiIntegrationTests.cs` retired).

## File Registry

| File | Purpose | Status |
|---|---|---|
| `ApiIntegrationTestBase.cs` | Shared `WebApplicationFactory<Program>` harness, `TestUserContext`, `TestCookieAuthHandler`, CSRF request builder, and SignalR `HubConnection` factory | Active |
| `AuthIntegrationTests.cs` | `/health`, `returnUrl` open-redirect guard, `/api/auth/me`, CSRF logout enforcement, and Logto OIDC BFF integration tests (`5` `[Fact]` tests) | Active |
| `GameHubAndWebSocketIntegrationTests.cs` | WebSocket `Origin` CSWSH guard and `GameHub` guest-vs-host authorization/token-recovery tests (`2` `[Fact]` tests) | Active |
| `ProfileAndTelemetryIntegrationTests.cs` | `/api/profile/*` validation/auth/guest-claim/rate-limit and OpenTelemetry `traceparent` span propagation tests (`3` `[Fact]` tests) | Active |
| `RoomReplayIntegrationTests.cs` | Anonymous `GET /api/rooms/{roomCode}/replay` status (`200`/`404`/`409`), redaction, and Postgres post-restart recovery tests (`2` `[Fact]` tests) | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only files in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../.docs/README.md).
