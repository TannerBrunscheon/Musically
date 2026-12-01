# Card 008 — OAuth (Google) & Passkeys (WebAuthn / FIDO2) Auth

- **Status:** `todo`
- **Depends On:** `002`, `004`

## Goal

Layer passwordless **Passkeys (WebAuthn / FIDO2)** and **Google OAuth** onto the self-hosted `musically.auth` cookie session and Vue 3 `LoginView` / `ProfileView` so players and hosts can sign in with 1 tap on mobile or desktop.

## Scope

1. **Google OAuth (`Microsoft.AspNetCore.Authentication.Google`):**
   * Wire `GET /api/auth/oauth/google/start` and `/api/auth/oauth/google/callback` issuing the same `musically.auth` `HttpOnly` cookie (relying on Card `002`'s `UseForwardedHeaders` + Caddy `trusted_proxies`).
   * Store external identities in `user_external_logins`; link by normalized email **only** when the provider confirms `email_verified = true` (preventing pre-hijacking).
2. **Passkeys / WebAuthn (`Fido2NetLib` + `@simplewebauthn/browser`):**
   * Wire registration (`/api/auth/passkey/register/{options,verify}`), login (`/api/auth/passkey/login/{options,verify}`), and `/profile` credential management (`GET /api/auth/passkeys`, `DELETE /api/auth/passkeys/{credentialId}`).
   * Persist single-use challenges in `webauthn_challenges` and consume atomically via `DELETE ... WHERE challenge_id = @id AND expires_at_utc > now() RETURNING *`, with rate limiting on `/api/auth/passkey/login/options` and periodic expired-challenge pruning.
   * Enforce the WebAuthn L2/L3 `sign_count` check: fail only if `(storedSignCount > 0 || newSignCount > 0) && newSignCount <= storedSignCount` (so synced Apple iCloud Keychain / Google Password Manager / 1Password passkeys sending `0` work seamlessly), plus `Auth:Passkeys:ServerDomain` / `Auth:Passkeys:Origins` validation.
3. **Vue 3 Auth & Profile UI (`Musically.Web`):**
   * Add **"Continue with Google"** and **"Sign in with Passkey"** buttons to `LoginView`, and a **Manage Passkeys** section to `ProfileView.vue`.

## Acceptance Criteria

- [ ] `dotnet test Musically.sln` passes (including unit tests for verified-email-only OAuth linking, atomic challenge replay rejection, and WebAuthn L2/L3 synced-passkey `sign_count = 0` checks).
- [ ] `npm --prefix Musically.Web run lint:oxlint && npm --prefix Musically.Web run build` passes cleanly.
- [ ] Passkey registration/login and Google OAuth issue the shared `musically.auth` cookie over Caddy (`:8080` and Railway `test`).
