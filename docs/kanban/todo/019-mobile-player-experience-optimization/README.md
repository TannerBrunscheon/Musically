# Card 019: Mobile-First Player Experience Optimization Pass

- **Status:** `todo`
- **Depends On:** `015`, `016`, `017`, `018` *(run as a dedicated polish pass once the full interface and Stage/Admin split are finalized)*

## Goal
Optimize every Player screen and interaction (`/play`, `/play/:roomCode`, Round/Song Summary, Final Standings, and post-game guest sign-up claim) heavily for mobile phones, since the overwhelming majority of players play from handheld phones while watching/listening to the shared Host/Stage screen.

## Scope

1. **Mobile Viewport, Safe Areas & Soft-Keyboard Ergonomics (`index.html`, `App.vue`, `PlayerView.vue`, `game.css`):**
   - Handle mobile virtual keyboards gracefully (`interactive-widget=resizes-content` and `VisualViewport` / sticky bottom guess dock) so tapping the guess field on iOS Safari and Android Chrome never pushes the **Song Title** / **Artist** `RevealBoard` or round countdown off-screen or hides cooldown/rejection banners behind the keyboard.
   - Ensure all player text inputs (`Room Code`, `Username`, `Guess`) use `font-size >= 16px` (`1rem`) on mobile to prevent automatic iOS browser zoom on focus, with mobile-friendly keyboard hints (`enterkeyhint="send"`, `autocapitalize="none"`, `autocorrect="off"` on guess inputs).
   - Replace `100vh` shell assumptions with `100dvh` (`dvh`) and honor notch/home-bar safe areas (`env(safe-area-inset-top)`, `env(safe-area-inset-bottom)`) so dynamic mobile address bars and bottom gesture bars never clip controls.

2. **Above-the-Fold Active Play Layout & Chrome Reduction (`App.vue`, `PlayerView.vue`, `RevealBoard.vue`):**
   - Slim down or collapse the global top navbar chrome while actively inside a room on `/play/:roomCode` (keeping a single compact sticky bar with Room Code, Round/Song badge, player score, reconnect indicator, and Leave icon) so `360×640`–`430×932` portrait viewports keep timer, Title board, Artist board, and Guess input visible above the fold at the same time.
   - Tune `RevealBoard.vue` tile dimensions, spacing, and word wrapping on narrow portrait screens (`< 400px`) using fluid `clamp()` sizing so long multi-word song titles and artist names wrap cleanly without horizontal page overflow or crowding out the input bar.
   - Give partially solved vs fully solved banners compact single-glance mobile styling without redundant wrapping or oversized alert padding.

3. **QR-Join Speed & One-Handed Touch Targets (`PlayerView.vue`):**
   - Streamline QR deep-link arrival (`/play/:roomCode`): compactly confirm the pre-filled room code, pair smoothly with the auto-suggested music username + shuffle button (`Card 018`), and keep primary actions (**Join Room**, **Shuffle**, **Guess**) within easy thumb reach with `>= 44×44px` minimum touch targets and crisp active/loading feedback.
   - Prevent accidental horizontal scroll or layout jumps when inline validation, cooldown timers, or rejection messages appear mid-round.

4. **Mobile Summary, Dual Standings & Post-Game Stat Claim (`Card 015` + `Card 018` Integration):**
   - Verify player-facing Round/Song Summary views, current-round vs overall rank callouts (`Card 015`), and end-of-game **Sign In & Claim These Stats** (`Card 018`) stack cleanly on narrow portrait devices with legible typography, unobstructed buttons, and zero clipped cards or tables.

5. **Mobile Network Resilience & Viewport Verification:**
   - Harden background/lock-screen resume handling on mobile browsers (`visibilitychange` / `pageshow` immediate connection health check and `RequestRoomSync` trigger) so players who switch apps or lock their phone mid-song resync countdown, masks, and cooldowns immediately on return.
   - Add automated mobile viewport verification (e.g., Playwright mobile device emulation across `375×667` and `390×844` plus Vitest component checks) confirming zero horizontal overflow, `>= 16px` input sizing, and unobstructed primary controls across Lobby, Playing, Summary, and Finished states.

## Acceptance Criteria
- [ ] On common mobile portrait viewports (`360×640`, `375×667`, `390×844`), all active play elements (compact header, countdown, Title & Artist `RevealBoard`, and guess bar) remain usable with zero horizontal overflow (`scrollWidth <= innerWidth`).
- [ ] Focusing any input on mobile does not trigger browser auto-zoom (`font-size >= 16px`), and opening the virtual keyboard during active play keeps the guess box, cooldown feedback, and masked clue visible.
- [ ] Primary interactive controls (**Join Room**, shuffle button, **Guess**, leave/claim buttons) meet `>= 44×44px` touch-target sizing and respect `safe-area-inset` spacing.
- [ ] Returning from mobile app-switch/sleep triggers immediate room-state resync without stale timer or mask drift.
- [ ] Automated mobile viewport tests pass in CI alongside existing `Musically.Web` unit tests.
