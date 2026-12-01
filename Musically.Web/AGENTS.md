# Musically.Web Rules

Full solution context lives in [../AGENTS.md](../AGENTS.md) and [../docs/architecture.md](../docs/architecture.md).

* **Stack:** Vue 3 (`<script setup lang="ts">`), TypeScript, Vite, Pinia, Bootstrap 5 + Bootstrap Icons, `@microsoft/signalr` (added in Card 004).
* **Strict Quality Gate:** Every frontend change must pass both `npm run lint:oxlint` (0 warnings, 0 errors) and `npm run build` (`vue-tsc --build` + `vite build`).
* **SignalR & Audio Rules:**
  * Always pin SignalR connections with `skipNegotiation: true` and `transport: HttpTransportType.WebSockets` for sticky Railway WebSocket routing.
  * Store `playerSessionId` in `localStorage` and `hostToken` in `sessionStorage` — never rely on `ConnectionId`.
  * Only the Host client renders/plays HTML5 `<audio>`; Players never stream or decode MP3 files.
  * Handle mobile Safari autoplay restrictions with an explicit user interaction unlock on Host startup.
