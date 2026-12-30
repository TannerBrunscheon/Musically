import { createPinia } from 'pinia';
import { describe, expect, it, vi } from 'vitest';
import { createSSRApp } from 'vue';
import { createMemoryHistory, createRouter } from 'vue-router';
import { renderToString } from 'vue/server-renderer';
import PlayerChatDrawer from '@/components/player/PlayerChatDrawer.vue';
import PlayerJoinForm from '@/components/player/PlayerJoinForm.vue';
import PlayerPlayingPanel from '@/components/player/PlayerPlayingPanel.vue';
import PlayerSummaryPanel from '@/components/player/PlayerSummaryPanel.vue';
import { isKeyboardViewportOpen } from '@/composables/player/useMobileViewport';
import { RoomStatus } from '@/types/game';

vi.mock('@/services/gameHubClient', () => ({
  gameHubClient: {
    player: {
      submitGuess: vi.fn().mockResolvedValue(undefined),
    },
    on: vi.fn(() => () => undefined),
  },
}));

function makeRouter() {
  return createRouter({
    history: createMemoryHistory(),
    routes: [
      { path: '/play', name: 'play', component: { template: '<div />' } },
      { path: '/play/:roomCode', name: 'play-room', component: { template: '<div />' } },
      { path: '/replay/:roomCode', name: 'replay', component: { template: '<div />' } },
    ],
  });
}

describe('Mobile-First Player UX (#40)', () => {
  describe('isKeyboardViewportOpen', () => {
    it('returns true when visualViewport shrinks below 78% of window height', () => {
      expect(isKeyboardViewportOpen(480, 844)).toBe(true);
      expect(isKeyboardViewportOpen(390, 667)).toBe(true);
    });

    it('returns false when viewport height is normal or invalid', () => {
      expect(isKeyboardViewportOpen(844, 844)).toBe(false);
      expect(isKeyboardViewportOpen(760, 844)).toBe(false);
      expect(isKeyboardViewportOpen(0, 0)).toBe(false);
      expect(isKeyboardViewportOpen(Number.NaN, 844)).toBe(false);
    });
  });

  describe('PlayerJoinForm mobile ergonomics', () => {
    it('shows compact QR prefill subtitle, keyboard hints, and touch targets', async () => {
      const router = makeRouter();
      await router.push('/play/AB12');
      await router.isReady();

      const app = createSSRApp(PlayerJoinForm, { joining: false, joinError: null });
      app.use(createPinia());
      app.use(router);

      const html = await renderToString(app);
      expect(html).toContain('Join a Game');
      expect(html).toContain('Room AB12 ready. Confirm your name and jump in.');
      expect(html).toContain('enterkeyhint="next"');
      expect(html).toContain('enterkeyhint="go"');
      expect(html).toContain('ms-touch-target');
    });
  });

  describe('PlayerPlayingPanel sticky dock & keyboard hints', () => {
    it('renders sticky guess dock with send hint and disabled autocapitalize', async () => {
      const app = createSSRApp(PlayerPlayingPanel, {
        joinedRoomCode: 'ABCD',
        currentRoundId: 'r1',
        playerSessionId: 'p1',
        status: RoomStatus.Playing,
        timeRemainingMs: 42000,
        progressPercent: 30,
        currentTitleMask: '____ ___ ____',
        currentArtistMask: '___ ____',
        hasSolvedTitle: false,
        hasSolvedArtist: false,
        hasSolvedCurrentSong: false,
        allowPlayerPass: true,
        personalOutcome: null,
      });

      const html = await renderToString(app);
      expect(html).toContain('ms-guess-dock');
      expect(html).toContain('enterkeyhint="send"');
      expect(html).toContain('autocapitalize="none"');
      expect(html).toContain('autocorrect="off"');
      expect(html).toContain('data-testid="player-guess-submit"');
      expect(html).toContain('data-testid="player-pass-button"');
    });
  });

  describe('PlayerChatDrawer controlled mobile bottom sheet', () => {
    it('renders native dialog bottom-sheet class, hides mobile floating trigger, and uses standard form-control input', async () => {
      const app = createSSRApp(PlayerChatDrawer, {
        publicMessages: [],
        directMessages: [],
        open: true,
        hideMobileTrigger: true,
      });

      const html = await renderToString(app);
      expect(html).toContain('<dialog');
      expect(html).toContain('ms-chat-dialog');
      expect(html).toContain('ms-input');
      expect(html).not.toContain('form-control-sm');
      expect(html).toContain('hidden md:flex');
      expect(html).toContain('enterkeyhint="send"');
    });
  });

  describe('PlayerSummaryPanel mobile action touch targets', () => {
    it('applies ms-touch-target to finished claim and navigation buttons', async () => {
      const router = makeRouter();
      await router.push('/play/ABCD');
      await router.isReady();

      const app = createSSRApp(PlayerSummaryPanel, {
        roomCode: 'ABCD',
        playerSessionId: 'p1',
        status: RoomStatus.Finished,
        gameRoundNumber: 1,
        roundNumber: 1,
        totalRounds: 1,
        songNumber: 1,
        roundSummary: null,
        personalOutcome: null,
        hasSolvedCurrentSong: false,
        callerTotalScore: 1000,
        callerRoundScore: 1000,
        roundsSolvedCount: 1,
        primaryPlacementRank: 1,
        secondaryPlacementRank: 1,
        finalRank: 1,
        primaryBoardTitle: 'Round 1',
        secondaryBoardTitle: 'Final Standings',
        primaryBoardPlayers: [],
        secondaryBoardPlayers: [],
        joinedDisplayName: 'Alice',
      });
      app.use(createPinia());
      app.use(router);

      const html = await renderToString(app);
      expect(html).toContain('Sign In &amp; Claim These Stats');
      expect(html).toContain('Join Another Room');
      expect(html).toContain('ms-touch-target');
    });
  });
});
