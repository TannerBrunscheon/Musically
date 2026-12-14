# Shelf Index: `Musically.API/Auth`

## Directory Mission
Logto OIDC BFF cookie authentication setup, Postgres XML key ring persistence, guest username suggestions, and `IUserSyncService` profile/claim synchronization.

## File Registry

| File | Purpose | Status |
|---|---|---|
| `AuthConfiguration.cs` | Logto OIDC + `HttpOnly` cookie registration and verified-email admin bootstrap handling | Active |
| `AuthConstants.cs` | Cookie scheme name, options (`AuthOptions`), and custom Musically claim type constants | Active |
| `PostgresXmlRepository.cs` | DataProtection `IXmlRepository` persisting encryption keys to `data_protection_keys` | Active |
| `GuestUsernameGenerator.cs` | Music-themed unique guest display name suggestions | Active |
| `UserSyncContracts.cs` / `IUserSyncService.cs` | User profile, stats, guest-claim records, and sync abstraction | Active |
| `OidcClaimsMapper.cs` | Pure Logto claim extraction and managed-claim cookie principal enrichment | Active |
| `UserSyncService.cs` | PostgreSQL user upsert, guest history claiming, and stats aggregation | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only files in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../.docs/README.md).
