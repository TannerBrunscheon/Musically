# Musically.Web Rules

Full solution context lives in [../AGENTS.md](../AGENTS.md), [../LLM_AGENT_GUIDE.md](../LLM_AGENT_GUIDE.md), and [../.docs/README.md](../.docs/README.md).

* **Stack:** Vue 3 (`<script setup lang="ts">`), TypeScript, Vite, Pinia, Tailwind CSS v4 + `@lucide/vue`, `@microsoft/signalr` (added in `#24`).
* **Strict Quality Gate:** Every frontend change must pass both `npm run lint:oxlint` (0 warnings, 0 errors) and `npm run build` (`vue-tsc --build` + `vite build`).
* **Playwright E2E Standard:** Browser E2E specs live in `e2e/` and run via `npm run test:e2e` against the local Docker Compose stack started with `ENABLE_DEV_LOGIN=true` (and in `.github/workflows/e2e.yml`).
  * Authenticate multi-user contexts via `e2e/fixtures/auth.ts` (`POST /api/dev/auth/login`) — never bypass API auth or hardcode credentials.
  * Attach `e2e/fixtures/health.ts` on every spec to assert zero `console.error`, uncaught `pageerror`, and HTTP `>= 500`, plus dark-mode WCAG contrast (`>= 4.5:1` normal / `>= 3.0:1` large text) on primary routes.
  * Isolate test data with unique `e2e-<suffix>` identifiers (no destructive DB truncation), avoid `waitForTimeout`, and verify **full leaderboards** (rank order, deltas, totals, nested team rows, League Standings) on gameplay/league specs.
* **SignalR & Audio Rules:**
  * Always pin SignalR clients to `skipNegotiation: true` and `transport: HttpTransportType.WebSockets` for sticky Railway WebSocket routing. Same-origin Caddy proxies `/api/*` and `/hubs/*` so the `HttpOnly` auth cookie travels automatically on WebSocket upgrades; restart `HubConnection` after sign-in/sign-out.
  * Store CSPRNG UUIDv4 `playerSessionId` in `localStorage` and `hostToken` in `sessionStorage` — never rely on `ConnectionId`. Keep player flows guest-first with optional Sign-In (redirecting via `/api/auth/login?returnUrl=...` to self-hosted Logto — zero frontend auth SDK), `/profile`, and Claim Guest History; require sign-in for Host room creation.
  * Only the Host client initializes `IHostAudioPlayer` (`Html5AudioPlayer` for `local` demo tracks or `SpotifyWebPlaybackPlayer` for `spotify` on desktop browsers with EME/DRM); Players never stream or decode audio.
  * Handle mobile Safari autoplay restrictions with an explicit user interaction unlock on Host startup.
* **Settings & Rules Tooltip Standard:** Non-obvious gameplay, scoring, reveal, and league rule controls (in `Game Rules`, `Show Controls`, and League/Season/Event rule panels) must include an `<InfoTooltip>` (`src/components/shared/InfoTooltip.vue`) hover/focus `<Info />` (`@lucide/vue`) icon with a concise, plain-English explanation (avoid math formulas or developer jargon). Omit redundant tooltips on self-evident fields (e.g., `League Name`, `Event Title`).
