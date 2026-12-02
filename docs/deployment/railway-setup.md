# Railway Setup & Deployment Walkthrough

> **Purpose:** Step-by-step runbook for hooking **Musically** up to Railway (`test` on `develop` and `production` on `main`), mirroring the `TeeTimeTally` 2-service + Flyway + PostgreSQL architecture.

---

## 1. Environment Isolation Rules

* **All agent/dev verification happens in local Docker Compose and Railway `test`.**
* **Production (`production` environment tracking `main`) is 100% user-controlled.** Never mutate or dump `production` databases or services without explicit sign-off.
* **Walking-Skeleton Ready:** The repository already includes `/health`, `/api/health`, `Musically.Database/migrations/V1__bootstrap.sql`, `Musically.Web` landing page, and Railway Infrastructure as Code ([`.railway/railway.ts`](../../.railway/railway.ts) + [`.github/workflows/railway-config.yml`](../../.github/workflows/railway-config.yml)), so GitHub Actions can provision the Railway `test` stack immediately.

---

## 2. Service & Configuration Registry (Non-Secret)

| Service / Key | Local Dev (`docker-compose.yaml`) | Railway `test` (`develop`) | Railway `production` (`main`) |
| :--- | :--- | :--- | :--- |
| **Postgres** | `postgres:17` (`musicallydb`) | Railway PostgreSQL (`Postgres` via `.railway/railway.ts`) | Railway PostgreSQL (`Postgres` via `.railway/railway.ts`) |
| **Flyway** | `/build/Dockerfiles/Flyway.Dockerfile` + `seeds/` | `/build/Dockerfiles/Flyway.Dockerfile` (`flyway migrate`, migrations only) | `/build/Dockerfiles/Flyway.Dockerfile` (`flyway migrate`, migrations only) |
| **API** | `http://localhost:5200` | Private internal URL (`http://${{API.RAILWAY_PRIVATE_DOMAIN}}:8080`) | Private internal URL (`http://${{API.RAILWAY_PRIVATE_DOMAIN}}:8080`) |
| **Web (Caddy + Vue 3)** | `http://localhost:8080` | Public Railway `*.up.railway.app` HTTPS domain | Public Custom / Railway HTTPS domain |
| **Auth** | Shared Dev **Logto** (OIDC BFF `HttpOnly` Cookie) | Shared Standalone **`Identity`** Railway Project (**Logto** via `TannerBrunscheon/Identity`) | Shared Standalone **`Identity`** Railway Project (**Logto** via `TannerBrunscheon/Identity`) |
| **Railway Config Region** | — | `us-east4-eqdc4a` (configured in `.railway/railway.ts`) | `us-east4-eqdc4a` |

---

## 2.1 Shared Self-Hosted Logto SSO (`Identity` Project) *(Required Before Card `002`)*

Logto runs in its own standalone **`Identity`** Railway project (not inside `Musically`), managed via Infrastructure as Code and GitHub Actions in the private **`TannerBrunscheon/Identity`** repository (`.railway/railway.ts` + `railwayapp/config@v1`), so **Musically**, **TeeTimeTally**, and future apps share one SSO service:

* **Live Auth / OIDC Issuer (`logto-auth`, port `3001`):** `https://logto-auth-production-1067af9e.up.railway.app/oidc` *(switch to `https://auth.<yourdomain>/oidc` once custom DNS is attached in `TannerBrunscheon/Identity`)*
* **Live Admin Console (`logto-admin`, port `3002`):** `https://logto-admin-production-5ad6b2ca.up.railway.app` *(uses `ADMIN_DISABLE_LOCALHOST=0` and `sleepApplication: false`)*

To hook **Musically** up in Logto Admin Console:

1. Open **`https://logto-admin-production-5ad6b2ca.up.railway.app`** and verify your desired sign-in methods under **Sign-in Experience -> Sign-up and sign-in** and **Connectors** (Email/Password, Google OAuth, Passkeys / MFA).
2. Go to **Applications -> Create Application -> Traditional Web** *(choose **Traditional Web**, not Single Page App, so `Musically.API` holds the Client Secret safely on the server)* and create a dedicated application for each environment (`Musically Web BFF (Local)`, `Musically Web BFF (Test)`, `Musically Web BFF (Prod)`):
   * Copy the **`App ID`** (`Logto__ClientId`) and **`App Secret`** (`Logto__ClientSecret`).
   * **Redirect URIs:** `https://<your-test-web-domain>/api/auth/callback` *(and `http://localhost:8080/api/auth/callback` for local Docker Compose)*
   * **Post sign-out redirect URIs:** `https://<your-test-web-domain>/api/auth/signout-callback` *(and `http://localhost:8080/api/auth/signout-callback`)*
3. Set `Logto__Authority` in `Musically`'s `API` variables to `https://logto-auth-production-1067af9e.up.railway.app/oidc` *(or `https://auth.<yourdomain>/oidc` once custom DNS is attached)*.

---

## 2.2 Optional Spotify Developer App Setup *(Starting Card `005`)*

Demo royalty-free tracks (`local`) work with zero external accounts. To let Hosts stream their own **Spotify Premium** playlists:

1. Log in to the **Spotify Developer Dashboard** with a Spotify Premium account and create an app (e.g., `Musically`).
2. Add exact **Redirect URIs**:
   * Railway `test`: `https://<your-test-web-domain>/api/music/spotify/callback`
   * Local dev: **`http://127.0.0.1:8080/api/music/spotify/callback`** *(strictly `127.0.0.1`, NOT `localhost` — Spotify rejects `localhost` redirect URIs)*
3. Copy **Client ID** (`Spotify__ClientId`) and **Client Secret** (`Spotify__ClientSecret`) into `API` environment variables.

---

## 3. Step-by-Step: Standing Up Railway `test` via GitOps

All Railway resources (`Postgres`, `Flyway`, `API`, `Web`, plus private networking, CORS, healthchecks, and Dockerfile build settings) are defined declaratively in [`.railway/railway.ts`](../../.railway/railway.ts) and applied automatically by [`.github/workflows/railway-config.yml`](../../.github/workflows/railway-config.yml).

### Step 1: Create the Railway Project, Environments & Tokens
1. Log in to **Railway** under workspace **`Tanner Brunscheon's Projects`**.
2. Click **New Project -> Empty Project** and name it **`Musically`**.
3. Open **Project Settings -> Environments**:
   * Create or rename **`test`** (tracks `develop`) and ensure **`production`** exists (tracks `main`).
4. Open **Project Settings -> Tokens** and create two Project Tokens:
   * **`test`** Project Token -> add in GitHub (**Settings -> Secrets and variables -> Actions**) as **`RAILWAY_TEST_TOKEN`**.
   * **`production`** Project Token -> add in GitHub as **`RAILWAY_PROD_TOKEN`**.

### Step 2: Provision the Stack via GitHub Actions
1. Any PR into `develop` touching `.railway/**` triggers **`Railway Config IaC / plan-test`** and posts the plan diff on the PR.
2. Merging the PR into `develop` triggers **`apply-test`**, which provisions `Postgres`, `Flyway`, `API`, and `Web` automatically with non-secret wiring already attached.
3. For initial bootstrap before the first `.railway/**` PR merges into `develop` (or if you want to push `test` directly once), you can run `railway link` (`Musically` -> `test`) and `railway config apply --environment test` after reviewing `railway config plan --environment test`.

### Step 3: Generate the Public `Web` Domain & Keep `API` Private Only
1. Confirm **`API`** has **no** public domain (**Settings -> Networking** stays private-only; Caddy proxies `/api/*`, `/hubs/*`, and `/media/*` internally).
2. On **`Web`**, open **Settings -> Networking -> Generate Domain** (port `8080`) to obtain `https://<musically-test>.up.railway.app`, then redeploy **`API`** once so `Cors__AllowedOrigins__0` (`https://${{Web.RAILWAY_PUBLIC_DOMAIN}}`) picks it up.

### Step 4: Add Auth & Music Variables *(Starting Cards `002` & `005`)*
Add secret values directly in Railway (`API` service **Variables**), and declare matching `preserve()` keys in [`.railway/railway.ts`](../../.railway/railway.ts) so IaC retains them across plans:
* *(Card `002`)* `Logto__Authority` = `https://logto-auth-production-1067af9e.up.railway.app/oidc` *(or `https://auth.<yourdomain>/oidc` once custom DNS is attached)*
* *(Card `002`)* `Logto__ClientId`, `Logto__ClientSecret`, and *(bootstrap only)* `Auth__BootstrapAdminEmail`
* *(Card `005`)* `Spotify__ClientId` and `Spotify__ClientSecret`

### Step 5: Smoke Test the Walking Skeleton
1. Open `https://<musically-test>.up.railway.app` in your browser.
2. Confirm the **"Musically — Bootstrap Ready"** card loads and the **Backend Health Probe (`/api/health`)** displays:
   * `Status: healthy`
   * `Service: Musically.API`
   * `Database: connected`

---

## 4. Production & Real-Time Scaling Notes (Cards `002`–`007`)

* **Disable App Sleeping in Production (and During Load Tests):** [`.railway/railway.ts`](../../.railway/railway.ts) sets `sleepApplication: true` **only** when `ctx.environment !== "production"`, keeping `production` `API` and `Web` always awake (`sleepApplication: false`) so active trivia rooms and WebSockets never sleep mid-game. Temporarily set `sleepApplication: false` in `test` via a PR during Card `006` load tests so cold starts don't drop WebSocket upgrades.
* **WebSocket Sticky Routing:** `Musically.Web` SignalR clients pin `skipNegotiation: true` + `HttpTransportType.WebSockets` (see [docs/signalr-contract.md](../signalr-contract.md)), and `Caddyfile` (`trusted_proxies static private_ranges`) proxies `/hubs/*` directly to `API`.
* **Single-Replica v1 (`numReplicas = 1`) & v2 Scaling Prerequisite:** v1 runs `numReplicas = 1` active `API` instance (capacity: 20 rooms × 100 players = 2,000 WebSockets), using `owner_instance_id` (`RAILWAY_REPLICA_ID`) + `rounds` for `< 5 s` crash/deploy state recovery. Do **not** set `replicas > 1` until the v2 owner-forwarding RPC layer is built, because `PostgreSignalR` only fans out server→client broadcasts and does not route client Hub commands to the room-owning replica.
* **Linking Local Railway CLI (Optional):**
  ```bash
  cd ~/Code/Musically
  railway link   # select Musically -> test environment
  railway logs --service API --environment test
  ```
