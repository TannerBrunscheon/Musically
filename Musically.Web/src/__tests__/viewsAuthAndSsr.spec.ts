import { createPinia, setActivePinia } from 'pinia';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { createSSRApp, h } from 'vue';
import { renderToString } from 'vue/server-renderer';
import App from '@/App.vue';
import { MemoryStorage } from '@/__tests__/helpers/memoryStorage';
import { createTestRouter } from '@/__tests__/helpers/testRouter';
import { useAuthStore } from '@/stores/useAuthStore';
import HomeView from '@/views/HomeView.vue';
import HostView from '@/views/HostView.vue';
import LeaguesView from '@/views/LeaguesView.vue';
import PlayerView from '@/views/PlayerView.vue';
import ProfileView from '@/views/ProfileView.vue';

describe('Views SSR rendering & auth gates', () => {
  beforeEach(() => {
    setActivePinia(createPinia());
    vi.stubGlobal('localStorage', new MemoryStorage());
    vi.stubGlobal('sessionStorage', new MemoryStorage());
    vi.stubGlobal(
      'fetch',
      vi.fn().mockResolvedValue(
        new Response(JSON.stringify({ status: 'ok', service: 'api', database: 'up', timestampUtc: '' }), {
          status: 200,
        }),
      ),
    );
  });

  afterEach(() => {
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
  });

  it('renders App navbar with Guest Mode and authenticated user badge', async () => {
    const pinia = createPinia();
    setActivePinia(pinia);
    const authStore = useAuthStore();
    authStore.initialized = true;
    authStore.user = null;

    const r = createTestRouter('/');
    await r.isReady();

    const guestApp = createSSRApp({ render: () => h(App) });
    guestApp.use(pinia);
    guestApp.use(r);
    const guestHtml = await renderToString(guestApp);
    expect(guestHtml).toContain('Guest Mode');
    expect(guestHtml).toContain('Sign In');

    authStore.user = {
      userId: '11111111-1111-4111-8111-111111111111',
      displayName: 'Host Star',
      avatarUrl: null,
      isAdmin: true,
    };
    const userApp = createSSRApp({ render: () => h(App) });
    userApp.use(pinia);
    userApp.use(r);
    const userHtml = await renderToString(userApp);
    expect(userHtml).toContain('Host Star');
    expect(userHtml).toContain('Admin');
    expect(userHtml).toContain('Sign Out');
  });

  it('renders HomeView with quick join form and quiet utility links', async () => {
    const pinia = createPinia();
    const r = createTestRouter('/');
    await r.isReady();

    const app = createSSRApp({ render: () => h(HomeView) });
    app.use(pinia);
    app.use(r);

    const html = await renderToString(app);
    expect(html).toContain('Solve the Track Before');
    expect(html).toContain('Enter Room Code');
    expect(html).toContain('Open Host Console');
    expect(html).toContain('Weekly Leagues');
    expect(html).toContain('Profile');
    expect(html).not.toContain('Full Player Lobby');
    expect(html).not.toContain('API:');
  });

  it('gates LeaguesView behind sign-in pitch when unauthenticated', async () => {
    const pinia = createPinia();
    setActivePinia(pinia);
    const authStore = useAuthStore();
    authStore.initialized = true;
    authStore.user = null;

    const r = createTestRouter('/leagues');
    await r.isReady();

    const app = createSSRApp({ render: () => h(LeaguesView) });
    app.use(pinia);
    app.use(r);

    const html = await renderToString(app);
    expect(html).toContain('Weekly Leagues');
    expect(html).toContain('season-long standings');
    expect(html).toContain('Sign In');
    expect(html).not.toContain('Logto');
    expect(html).not.toContain('persistent');
    expect(html).not.toContain('Authentication is required.');
  });

  it('gates HostView behind sign-in when unauthenticated and shows Create Room when signed in', async () => {
    const pinia = createPinia();
    setActivePinia(pinia);
    const authStore = useAuthStore();
    authStore.initialized = true;
    authStore.user = null;

    const r = createTestRouter('/host');
    await r.isReady();

    const unauthApp = createSSRApp({ render: () => h(HostView) });
    unauthApp.use(pinia);
    unauthApp.use(r);
    const unauthHtml = await renderToString(unauthApp);
    expect(unauthHtml).toContain('Sign In to Host a Room');
    expect(unauthHtml).toContain('Sign In to Host');
    expect(unauthHtml).not.toContain('Logto');
    expect(unauthHtml).not.toContain('seamlessly');

    authStore.user = {
      userId: '11111111-1111-4111-8111-111111111111',
      displayName: 'DJ Host',
      avatarUrl: null,
      isAdmin: false,
    };
    const authApp = createSSRApp({ render: () => h(HostView) });
    authApp.use(pinia);
    authApp.use(r);
    const authHtml = await renderToString(authApp);
    expect(authHtml).toContain('Create a Game Room');
    expect(authHtml).toContain('Rejoin Existing Room');
  });

  it('pre-fills PlayerView room code from route param for guest-first join', async () => {
    const pinia = createPinia();
    setActivePinia(pinia);
    const r = createTestRouter('/play/SONG');
    await r.isReady();

    const app = createSSRApp({ render: () => h(PlayerView) });
    app.use(pinia);
    app.use(r);

    const html = await renderToString(app);
    expect(html).toContain('Join a Game');
    expect(html).toContain('SONG');
    expect(html).toContain('Sign in to Save Stats');
  });

  it('renders ProfileView sign-in gate when signed out and stats/claim controls when signed in', async () => {
    const pinia = createPinia();
    setActivePinia(pinia);
    const authStore = useAuthStore();
    authStore.initialized = true;
    authStore.user = null;

    const r = createTestRouter('/profile');
    await r.isReady();

    const unauthApp = createSSRApp({ render: () => h(ProfileView) });
    unauthApp.use(pinia);
    unauthApp.use(r);
    const unauthHtml = await renderToString(unauthApp);
    expect(unauthHtml).toContain('Sign In to View Your Profile');
    expect(unauthHtml).not.toContain('Logto');

    authStore.user = {
      userId: '11111111-1111-4111-8111-111111111111',
      displayName: 'Trivia Ace',
      avatarUrl: null,
      isAdmin: false,
    };
    authStore.stats = {
      gamesPlayed: 5,
      roundsSolved: 24,
      totalPoints: 19250,
      averageSolveTimeMs: 6400,
    };

    const authApp = createSSRApp({ render: () => h(ProfileView) });
    authApp.use(pinia);
    authApp.use(r);
    const authHtml = await renderToString(authApp);
    expect(authHtml).toContain('Match Wins');
    expect(authHtml).toContain('Lifetime Stats');
    expect(authHtml).toContain('Claim Guest Game History');
    expect(authHtml).toContain('6.4s');
    expect(authHtml).toContain('19,250');
    expect(authHtml).not.toContain('Authenticated via Logto');
  });
});

describe('Card 018 guest usernames and claim flow', () => {
  beforeEach(() => {
    setActivePinia(createPinia());
    vi.stubGlobal('localStorage', new MemoryStorage());
    vi.stubGlobal('sessionStorage', new MemoryStorage());
  });

  afterEach(() => {
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
  });

  it('renders username shuffle control for guests in PlayerView and generates music names', async () => {
    const { generateLocalMusicGuestName } = await import('@/utils/guestNames');
    const generated = generateLocalMusicGuestName();
    expect(generated.length).toBeGreaterThanOrEqual(4);
    expect(generated.length).toBeLessThanOrEqual(40);

    const pinia = createPinia();
    setActivePinia(pinia);
    const authStore = useAuthStore();
    authStore.initialized = true;
    authStore.user = null;

    const r = createTestRouter('/play/ABCD');
    await r.isReady();

    const app = createSSRApp({ render: () => h(PlayerView) });
    app.use(pinia);
    app.use(r);

    const html = await renderToString(app);
    expect(html).toContain('Your Username');
    expect(html).toContain('Roll a random music username');
    expect(html).toContain('<svg');
    expect(html).not.toContain('bi-shuffle');
  });

  it('updates authStore user displayName when claimGuest adopts a guest username', async () => {
    const pinia = createPinia();
    setActivePinia(pinia);
    const authStore = useAuthStore();
    authStore.initialized = true;
    authStore.user = {
      userId: '22222222-2222-4222-8222-222222222222',
      displayName: 'freshuser@musically.test',
      avatarUrl: null,
      isAdmin: false,
    };

    const fetchMock = vi.fn(async () =>
      new Response(
        JSON.stringify({
          claimedRooms: 1,
          claimedRoundResults: 3,
          displayName: 'VinylFox',
        }),
        { status: 200 },
      ),
    );
    vi.stubGlobal('fetch', fetchMock);

    const res = await authStore.claimGuest('11111111-1111-4111-8111-111111111111', true);
    expect(res.claimedRooms).toBe(1);
    expect(res.displayName).toBe('VinylFox');
    expect(authStore.displayName).toBe('VinylFox');
    expect(fetchMock).toHaveBeenCalledTimes(1);
  });

  it('fetches /api/profile/suggest-username when online and falls back locally on failure', async () => {
    const { fetchSuggestedGuestUsername } = await import('@/utils/guestNames');

    vi.stubGlobal(
      'fetch',
      vi.fn(async (url: string) => {
        expect(url).toBe('/api/profile/suggest-username?roomCode=AB12');
        return new Response(JSON.stringify({ username: 'DiscoFox' }), { status: 200 });
      }),
    );
    expect(await fetchSuggestedGuestUsername('ab12')).toBe('DiscoFox');

    vi.stubGlobal(
      'fetch',
      vi.fn(async () => new Response(JSON.stringify({}), { status: 500 })),
    );
    const fallback = await fetchSuggestedGuestUsername('ab12');
    expect(fallback.length).toBeGreaterThanOrEqual(4);
    expect(fallback.length).toBeLessThanOrEqual(40);
  });
});
