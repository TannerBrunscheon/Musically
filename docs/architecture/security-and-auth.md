# Security, Auth BFF & Provider Controls

## Shared Self-Hosted Logto OIDC BFF
- Authentication UI, Email/Password, Social OAuth, and Passkeys run in the standalone **Logto** Railway `Identity` project (`TannerBrunscheon/Identity`). `Musically.API` holds zero passwords.
- `AddCookie` (`musically.auth`, `HttpOnly`, `SameSite=Lax`, `Always` non-Dev / `SameAsRequest` Dev, `401` JSON on `/api/*`) pairs with `AddOpenIdConnect` (`ResponseType = "code"`, PKCE, `GetClaimsFromUserInfoEndpoint = true`).
- ASP.NET Core Data Protection keys persist in PostgreSQL `data_protection_keys` (`IXmlRepository`) so auth & OIDC cookies survive deploys.
- `ForwardedHeadersOptions` (`XForwardedProto`, `XForwardedHost`, `ForwardLimit = 2`) runs behind Caddy `trusted_proxies`.

## Boundary & Endpoint Protections
- **Zero Frontend Tokens:** `Musically.Web` installs zero OIDC SDKs and holds zero JWTs. WebSockets inherit `HttpOnly` auth cookies over same-origin Caddy.
- **Open-Redirect Guard:** `GET /api/auth/login` accepts strictly local `returnUrl` (`StartsWith('/') && !StartsWith("//")`).
- **CSRF Protection:** Mutating `/api/*` endpoints check `Origin` / `X-Requested-With`.
- **CSWSH Guard:** Dedicated `/hubs/*` middleware validates WebSocket `Origin` explicitly (rejects mismatched origins with `403`, never falls back to `AllowAnyOrigin()`).
- **Verified-Email Admin Bootstrap:** `Auth__BootstrapAdminEmail` promotes `is_admin = true` in `OnTokenValidated` ONLY when Logto `/oidc/me` reports `email_verified = true` AND zero admins exist yet in `users`.

## Hub & Provider Isolation
- **Anonymous Guest Play:** `GameHub` has NO class-level `[Authorize]`. All Host methods require `[Authorize]` + verified `host_user_id` + `hostToken`.
- **Identity & Secret Separation:** Broadcast public `public_player_id` (`Guid`), never secret `playerSessionId` (`localStorage` CSPRNG UUIDv4).
- **Music Providers (`IMusicProvider`):** `user_music_connections.encrypted_refresh_token` is encrypted via `IDataProtector`. Players never receive `playbackUri` or Spotify tokens (`127.0.0.1` callback loopback in local dev).
