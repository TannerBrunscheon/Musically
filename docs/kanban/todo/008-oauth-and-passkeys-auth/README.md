# Card 008 — OAuth (Google) & Passkeys (WebAuthn / FIDO2) Auth

- **Status:** `todo`
- **Depends On:** `002`

## Goal

Add passwordless **Passkeys (WebAuthn / FIDO2)** and **Google OAuth** on top of the self-hosted `musically.auth` cookie session so players and hosts can sign in with 1 tap on mobile or desktop.

## Scope

1. **Reverse Proxy Forwarded Headers (`Musically.API/Program.cs`):**
   * Configure `UseForwardedHeaders` (`XForwardedProto`, `XForwardedHost`) so Caddy/Railway TLS termination generates accurate `https://` OAuth callback URIs and WebAuthn origin checks.
2. **Google OAuth (`Microsoft.AspNetCore.Authentication.Google`):**
   * Wire `GET /api/auth/oauth/google/start` and `/api/auth/oauth/google/callback` issuing the same `musically.auth` `HttpOnly` cookie.
   * Store external identities in `user_external_logins`; link by normalized email **only** when the provider confirms `email_verified = true` (preventing pre-hijacking).
3. **Passkeys / WebAuthn (`Fido2NetLib` + `@simplewebauthn/browser`):**
   * Wire registration (`/api/auth/passkey/register/{options,verify}`), login (`/api/auth/passkey/login/{options,verify}`), and `/profile` credential management (`GET /api/auth/passkeys`, `DELETE /api/auth/passkeys/{credentialId}`).
   * Persist single-use challenges in `webauthn_challenges` and consume atomically via `DELETE ... WHERE challenge_id = @id AND expires_at_utc > now() RETURNING *` so multi-replica API instances reject replays without sticky sessions.
   * Verify `sign_count` monotonicity and `Auth:Passkeys:ServerDomain` / `Auth:Passkeys:Origins`.
4. **Vue 3 Auth & Profile UI (`Musically.Web`):**
   * Add **"Continue with Google"** and **"Sign in with Passkey"** buttons to `LoginView`, and a **Manage Passkeys** section to `ProfileView.vue`.

## Acceptance Criteria

- [ ] `dotnet test Musically.sln` passes (including unit tests for verified-email-only OAuth linking, atomic challenge replay rejection, and `sign_count` checks).
- [ ] `npm --prefix Musically.Web run lint:oxlint && npm --prefix Musically.Web run build` passes cleanly.
- [ ] Passkey registration/login and Google OAuth issue the shared `musically.auth` cookie over Caddy (`:8080` and Railway `test`) across multiple API replicas.
