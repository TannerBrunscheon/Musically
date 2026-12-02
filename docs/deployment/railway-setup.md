# Railway Setup & Deployment Walkthrough

> **Purpose:** Step-by-step runbook for hooking **Musically** up to Railway (`test` on `develop` and `production` on `main`), mirroring the `TeeTimeTally` 2-service + Flyway + PostgreSQL architecture.

---

## 1. Environment Isolation Rules

* **All agent/dev verification happens in local Docker Compose and Railway `test`.**
* **Production (`production` environment tracking `main`) is 100% user-controlled.** Never mutate or dump `production` databases or services without explicit sign-off.
* **Walking-Skeleton Ready:** The repository already includes `/health`, `/api/health`, `Musically.Database/migrations/V1__bootstrap.sql`, `Musically.Web` landing page, and all 3 Railway Config-as-Code manifests (`/build/Railway/*.railway.json`), so you can stand up the Railway `test` pipeline immediately.

---

## 2. Service & Configuration Registry (Non-Secret)

| Service / Key | Local Dev (`docker-compose.yaml`) | Railway `test` (`develop`) | Railway `production` (`main`) |
| :--- | :--- | :--- | :--- |
| **Postgres** | `postgres:17` (`musicallydb`) | Railway PostgreSQL Plugin | Railway PostgreSQL Plugin |
| **Flyway** | `/build/Dockerfiles/Flyway.Dockerfile` + `seeds/` | `/build/Railway/flyway.railway.json` (migrations only) | `/build/Railway/flyway.railway.json` (migrations only) |
| **API** | `http://localhost:5200` | Private internal URL (`http://${{API.RAILWAY_PRIVATE_DOMAIN}}:8080`) | Private internal URL (`http://${{API.RAILWAY_PRIVATE_DOMAIN}}:8080`) |
| **Web (Caddy + Vue 3)** | `http://localhost:8080` | Public Railway `*.up.railway.app` HTTPS domain | Public Custom / Railway HTTPS domain |
| **Auth** | Shared Dev **Logto** (OIDC BFF `HttpOnly` Cookie) | Shared Standalone **`Identity`** Railway Project (**Logto** via `TannerBrunscheon/Identity`) | Shared Standalone **`Identity`** Railway Project (**Logto** via `TannerBrunscheon/Identity`) |
| **Railway Config Region** | — | `us-east4-eqdc4a` (configured in `*.railway.json`) | `us-east4-eqdc4a` |

---

## 2.1 Shared Self-Hosted Logto SSO (`Identity` Project) *(Required Before Card `002`)*

Logto runs in its own standalone **`Identity`** Railway project (not inside `Musically`), managed via Infrastructure as Code and GitHub Actions in the private **`TannerBrunscheon/Identity`** repository (`.railway/railway.ts` + `railwayapp/config@v1`), so **Musically**, **TeeTimeTally**, and future apps share one SSO service:

1. If you haven't deployed **`Identity`** yet, follow the setup steps in **`TannerBrunscheon/Identity`** `README.md`:
   * Create an empty **`Identity`** project in Railway, add its `production` Project Token as `RAILWAY_TOKEN` in `TannerBrunscheon/Identity` GitHub Secrets, and merge PR #1 to provision `postgres`, `logto-auth` (port `3001`), and `logto-admin` (port `3002`) without Redis.
   * Attach your custom domain (recommended: `auth.<yourdomain>` -> `logto-auth` port `3001`) or generate Railway domains on `logto-auth` (`3001`) and `logto-admin` (`3002`), then create your Logto owner account and enable Email/Password, Google OAuth, and Passkeys/MFA.
2. In **Logto Admin Console**, go to **Applications -> Create Application -> Traditional Web** *(choose **Traditional Web**, not Single Page App, so `Musically.API` holds the Client Secret safely on the server)* and create a dedicated application for each environment (`Musically Web BFF (Test)`, `Musically Web BFF (Prod)`, and optionally local dev):
   * Copy the **`App ID`** (`Logto__ClientId`) and **`App Secret`** (`Logto__ClientSecret`).
   * **Redirect URIs:** `https://<your-test-web-domain>/api/auth/callback` *(and `http://localhost:8080/api/auth/callback` for local Docker Compose)*
   * **Post sign-out redirect URIs:** `https://<your-test-web-domain>/api/auth/signout-callback` *(and `http://localhost:8080/api/auth/signout-callback`)*
3. Set `Logto__Authority` in `Musically`'s `API` variables to `https://auth.<yourdomain>/oidc` *(or `https://<logto-auth>.up.railway.app/oidc` before custom DNS is attached)*.

---

## 2.2 Optional Spotify Developer App Setup *(Starting Card `005`)*

Demo royalty-free tracks (`local`) work with zero external accounts. To let Hosts stream their own **Spotify Premium** playlists:

1. Log in to the **Spotify Developer Dashboard** with a Spotify Premium account and create an app (e.g., `Musically`).
2. Add exact **Redirect URIs**:
   * Railway `test`: `https://<your-test-web-domain>/api/music/spotify/callback`
   * Local dev: **`http://127.0.0.1:8080/api/music/spotify/callback`** *(strictly `127.0.0.1`, NOT `localhost` — Spotify rejects `localhost` redirect URIs)*
3. Copy **Client ID** (`Spotify__ClientId`) and **Client Secret** (`Spotify__ClientSecret`) into `API` environment variables.

---

## 3. Step-by-Step: Standing Up Railway `test` (Right Now)

### Step 1: Create the Railway Project & Environments
1. Log in to **Railway** under workspace **`Tanner Brunscheon's Projects`**.
2. Click **New Project -> Empty Project** and name it **`Musically`**.
3. Open **Project Settings -> Environments**:
   * Rename or create **`test`** and set its default GitHub branch trigger to **`develop`**.
   * Ensure **`production`** exists and tracks **`main`** (keep `production` empty/paused until you are ready to merge `develop` -> `main`).
4. Switch the dashboard view to the **`test`** environment for all steps below.

### Step 2: Provision PostgreSQL
1. Click **+ Create -> Database -> Add PostgreSQL**.
2. Wait for the `Postgres` service to initialize and verify it exposes `PGHOST`, `PGPORT`, `PGDATABASE`, `PGUSER`, and `PGPASSWORD`.

### Step 3: Add the `Flyway` Migration Service
1. Click **+ Create -> GitHub Repo** -> select **`TannerBrunscheon/Musically`**.
2. Name the service **`Flyway`** and connect branch **`develop`**.
3. Under **Settings -> Config-as-Code**, set **Railway Config File** to:
   ```text
   /build/Railway/flyway.railway.json
   ```
4. Under **Variables**, add:
   * `FLYWAY_URL` = `jdbc:postgresql://${{Postgres.PGHOST}}:${{Postgres.PGPORT}}/${{Postgres.PGDATABASE}}`
   * `FLYWAY_USER` = `${{Postgres.PGUSER}}`
   * `FLYWAY_PASSWORD` = `${{Postgres.PGPASSWORD}}`
5. Deploy `Flyway` and confirm logs report `V1__bootstrap.sql` applied cleanly and exit code `0`.

### Step 4: Add the `API` Service (.NET 10)
1. Click **+ Create -> GitHub Repo** -> select **`TannerBrunscheon/Musically`**.
2. Name the service **`API`** and connect branch **`develop`**.
3. Under **Settings -> Config-as-Code**, set **Railway Config File** to:
   ```text
   /build/Railway/api.railway.json
   ```
4. Under **Settings -> Networking**, keep it **Private Only** (do **not** generate a public domain; Caddy proxies `/api/*`, `/hubs/*`, and `/media/*` internally over Railway private networking).
5. Under **Variables**, add:
   * `ASPNETCORE_ENVIRONMENT` = `Staging`
   * `ASPNETCORE_URLS` = `http://+:8080`
   * `DBConnectionString` = `Host=${{Postgres.PGHOST}};Port=${{Postgres.PGPORT}};Database=${{Postgres.PGDATABASE}};Username=${{Postgres.PGUSER}};Password=${{Postgres.PGPASSWORD}}`
   * `Cors__AllowedOrigins__0` = `https://<your-test-web-domain>` *(set after Step 5 generates the Web domain)*
   * *(Starting Card `002`)* `Logto__Authority` = `https://auth.<yourdomain>/oidc` *(or `https://<logto-auth>.up.railway.app/oidc` before custom DNS is attached)*
   * *(Starting Card `002`)* `Logto__ClientId` = `<logto-traditional-web-app-id>`
   * *(Starting Card `002`)* `Logto__ClientSecret` = `<logto-traditional-web-app-secret>`
   * *(Optional, starting Card `002`)* `Auth__BootstrapAdminEmail` = `<your-email>` *(auto-promotes your account on first Logto sign-in only when Logto `/oidc/me` confirms `email_verified = true` and zero admins exist; remove afterward)*
   * *(Optional, starting Card `005`)* `Spotify__ClientId` and `Spotify__ClientSecret` *(for Host Spotify Premium playlist playback)*
6. Deploy `API` and verify the `/health` check passes.

### Step 5: Add the `Web` Service (Vue 3 + Caddy 2)
1. Click **+ Create -> GitHub Repo** -> select **`TannerBrunscheon/Musically`**.
2. Name the service **`Web`** and connect branch **`develop`**.
3. Under **Settings -> Config-as-Code**, set **Railway Config File** to:
   ```text
   /build/Railway/web.railway.json
   ```
4. Under **Settings -> Networking**, click **Generate Domain** to get your public `https://<musically-test>.up.railway.app` URL.
5. Under **Variables**, add:
   * `API_INTERNAL_URL` = `http://${{API.RAILWAY_PRIVATE_DOMAIN}}:8080` *(Note: `Web` needs zero auth env vars or secrets because OIDC runs server-side on `API`!)*
6. Go back to the **`API`** service and set `Cors__AllowedOrigins__0` to your generated `https://<musically-test>.up.railway.app` URL, then redeploy if needed.

### Step 6: Smoke Test the Walking Skeleton
1. Open `https://<musically-test>.up.railway.app` in your browser.
2. Confirm the **"Musically — Bootstrap Ready"** card loads and the **Backend Health Probe (`/api/health`)** displays:
   * `Status: healthy`
   * `Service: Musically.API`
   * `Database: connected`

---

## 4. Production & Real-Time Scaling Notes (Cards `002`–`007`)

* **Disable App Sleeping in Production (and During Load Tests):** `api.railway.json` and `web.railway.json` already set `"sleepApplication": true` **only** under `environments.test`, while keeping `"sleepApplication": false` for `production` so active trivia rooms and WebSockets never sleep mid-game. Temporarily disable `sleepApplication` on `test` during Card `006` load tests so cold starts don't drop WebSocket upgrades.
* **WebSocket Sticky Routing:** `Musically.Web` SignalR clients pin `skipNegotiation: true` + `HttpTransportType.WebSockets` (see [docs/signalr-contract.md](../signalr-contract.md)), and `Caddyfile` (`trusted_proxies static private_ranges`) proxies `/hubs/*` directly to `API`.
* **Single-Replica v1 (`numReplicas = 1`) & v2 Scaling Prerequisite:** v1 runs `numReplicas = 1` active `API` instance (capacity: 20 rooms × 100 players = 2,000 WebSockets), using `owner_instance_id` (`RAILWAY_REPLICA_ID`) + `rounds` for `< 5 s` crash/deploy state recovery. Do **not** set `numReplicas > 1` until the v2 owner-forwarding RPC layer is built, because `PostgreSignalR` only fans out server→client broadcasts and does not route client Hub commands to the room-owning replica.
* **Linking Local Railway CLI (Optional):**
  ```bash
  cd ~/Code/Musically
  railway link   # select Musically -> test environment
  railway logs --service API --environment test
  ```
