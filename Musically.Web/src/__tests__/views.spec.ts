import { createPinia, setActivePinia } from 'pinia';
import { type ComponentInternalInstance, createSSRApp, h } from 'vue';
import { createMemoryHistory, createRouter } from 'vue-router';
import { renderToString } from 'vue/server-renderer';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import App from '@/App.vue';
import LeaderboardPanel from '@/components/LeaderboardPanel.vue';
import PaginatedLobbyRoster from '@/components/PaginatedLobbyRoster.vue';
import RevealBoard from '@/components/RevealBoard.vue';
import { routes } from '@/router';
import { gameHubClient } from '@/services/gameHubClient';
import { useAuthStore } from '@/stores/useAuthStore';
import type {
  MusicProviderInfo,
  PlayerSummaryDto,
  SpotifyPlaylistSummary,
} from '@/types/game';
import HomeView from '@/views/HomeView.vue';
import HostView from '@/views/HostView.vue';
import PlayerView from '@/views/PlayerView.vue';
import ProfileView from '@/views/ProfileView.vue';

class MemoryStorage implements Storage {
  private readonly store = new Map<string, string>();
  get length(): number {
    return this.store.size;
  }
  clear(): void {
    this.store.clear();
  }
  getItem(key: string): string | null {
    return this.store.get(key) ?? null;
  }
  key(index: number): string | null {
    return Array.from(this.store.keys())[index] ?? null;
  }
  removeItem(key: string): void {
    this.store.delete(key);
  }
  setItem(key: string, value: string): void {
    this.store.set(key, value);
  }
}

function createTestRouter(initialPath = '/') {
  const testRouter = createRouter({
    history: createMemoryHistory(),
    routes,
  });
  void testRouter.push(initialPath);
  return testRouter;
}

describe('Router configuration', () => {
  it('resolves home, host, play (with optional roomCode), and profile routes', async () => {
    const r = createTestRouter('/');
    await r.isReady();
    expect(r.currentRoute.value.name).toBe('home');

    await r.push('/host/AB12');
    expect(r.currentRoute.value.name).toBe('host');
    expect(r.currentRoute.value.params.roomCode).toBe('AB12');

    await r.push('/play/XYZ9');
    expect(r.currentRoute.value.name).toBe('play');
    expect(r.currentRoute.value.params.roomCode).toBe('XYZ9');

    await r.push('/profile');
    expect(r.currentRoute.value.name).toBe('profile');

    await r.push('/non-existent-route');
    expect(r.currentRoute.value.name).toBe('home');
  });
});

describe('RevealBoard.vue', () => {
  it('renders masked words, revealed characters, punctuation, paused, and solved states', async () => {
    const app = createSSRApp({
      render: () =>
        h(RevealBoard, {
          mask: 'B___ & __!',
          isPaused: true,
          solved: true,
        }),
    });

    const html = await renderToString(app);
    expect(html).toContain('reveal-board--paused');
    expect(html).toContain('reveal-board--solved');
    expect(html).toContain('reveal-tile--revealed');
    expect(html).toContain('reveal-tile--hidden');
    expect(html).toContain('reveal-tile--punct');
    expect(html).toContain('&amp;');
    expect(html).toContain('!');
    expect((html.match(/class="reveal-word"/g) ?? []).length).toBe(3);
  });

  it('shows placeholder text when mask is empty', async () => {
    const app = createSSRApp({
      render: () => h(RevealBoard, { mask: '' }),
    });
    const html = await renderToString(app);
    expect(html).toContain('Preparing song board...');
  });
});

describe('LeaderboardPanel.vue', () => {
  it('renders Top-3 podium, caps entries to Top 15, shows last round points, and highlights current player', async () => {
    const players: PlayerSummaryDto[] = Array.from({ length: 18 }, (_, i) => ({
      playerId: `player-${i + 1}`,
      displayName: `Player ${i + 1}`,
      totalScore: 2000 - i * 50,
      lastRoundPoints: i === 0 ? 920 : i === 2 ? 700 : null,
      isRegistered: i % 2 === 0,
    }));

    const app = createSSRApp({
      render: () =>
        h(LeaderboardPanel, {
          players,
          title: 'Final Standings',
          showPodium: true,
          showLastRoundPoints: true,
          highlightDisplayName: 'Player 3',
        }),
    });

    const html = await renderToString(app);
    expect(html).toContain('1st Place');
    expect(html).toContain('2nd Place');
    expect(html).toContain('3rd Place');
    expect(html).toContain('+920');
    expect(html).toContain('+700');
    expect(html).toContain('ms-leaderboard-row--highlight');
    expect(html).toContain('Player 15');
    expect(html).not.toContain('Player 16');
  });
});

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

  it('renders HomeView with quick join form and CTAs', async () => {
    const pinia = createPinia();
    const r = createTestRouter('/');
    await r.isReady();

    const app = createSSRApp({ render: () => h(HomeView) });
    app.use(pinia);
    app.use(r);

    const html = await renderToString(app);
    expect(html).toContain('Quick Join a Room');
    expect(html).toContain('Host a Room');
    expect(html).toContain('Player Profile &amp; Stats');
  });

  it('gates HostView behind Logto sign-in when unauthenticated and shows Create Room when signed in', async () => {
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
    expect(authHtml).toContain('Lifetime Stats');
    expect(authHtml).toContain('Claim Guest Game History');
    expect(authHtml).toContain('6.4s');
    expect(authHtml).toContain('19,250');
  });
});

interface HostViewExposed {
  providerTypeInput: { value: string };
  selectedSpotifyPlaylistId: { value: string };
  spotifyPlaylists: { value: SpotifyPlaylistSummary[] };
  spotifyConnected: { value: boolean | null };
  spotifyConfigured: { value: boolean | null };
  handleCreateRoom: () => Promise<void>;
  handleDisconnectSpotify: () => Promise<void>;
  handleConnectSpotify: () => void;
}

async function renderHostViewForTest(
  path: string,
  options: { selectSpotify?: boolean } = {},
): Promise<{ html: string; exposed: HostViewExposed }> {
  const pinia = createPinia();
  setActivePinia(pinia);
  const authStore = useAuthStore();
  authStore.initialized = true;
  authStore.user = {
    userId: '11111111-1111-4111-8111-111111111111',
    displayName: 'DJ Host',
    avatarUrl: null,
    isAdmin: false,
  };

  const r = createTestRouter(path);
  await r.isReady();

  let hostExposed: HostViewExposed | null = null;
  const app = createSSRApp({ render: () => h(HostView) });
  app.use(pinia);
  app.use(r);
  app.mixin({
    created(this: { $: ComponentInternalInstance }) {
      if (this.$.type === HostView) {
        hostExposed = this.$.exposed as unknown as HostViewExposed;
        if (options.selectSpotify) {
          hostExposed.providerTypeInput.value = 'spotify';
        }
      }
    },
  });

  const html = await renderToString(app);
  if (!hostExposed) {
    throw new Error('Expected HostView instance to be captured during render.');
  }
  return { html, exposed: hostExposed };
}

describe('HostView Spotify OAuth & playlist picker', () => {
  let assignMock: ReturnType<typeof vi.fn>;

  beforeEach(() => {
    setActivePinia(createPinia());
    assignMock = vi.fn();
    vi.stubGlobal('localStorage', new MemoryStorage());
    vi.stubGlobal('sessionStorage', new MemoryStorage());
    vi.stubGlobal('location', { assign: assignMock, origin: 'http://localhost' });
    vi.stubGlobal('navigator', {
      requestMediaKeySystemAccess: vi.fn().mockResolvedValue({}),
    });
  });

  afterEach(() => {
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
  });

  it('renders Connect Spotify Premium CTA when /api/music/providers reports spotify unlinked', async () => {
    const providers: MusicProviderInfo[] = [
      { providerType: 'local', displayName: 'Built-in Demo Pack', configured: true, connected: true },
      { providerType: 'spotify', displayName: 'Spotify Premium', configured: true, connected: false },
    ];

    const fetchMock = vi.fn(async (url: string) => {
      if (url === '/api/music/providers') {
        return new Response(JSON.stringify(providers), { status: 200 });
      }
      return new Response(JSON.stringify({}), { status: 404 });
    });
    vi.stubGlobal('fetch', fetchMock);

    const { html, exposed } = await renderHostViewForTest('/host', { selectSpotify: true });

    expect(html).toContain('Connect Spotify Premium');
    expect(html).toMatch(/<button[^>]*disabled[^>]*>(?:(?!<\/button>)[\s\S])*Create Room/);
    expect(exposed.spotifyConfigured.value).toBe(true);
    expect(exposed.spotifyConnected.value).toBe(false);

    exposed.handleConnectSpotify();
    expect(assignMock).toHaveBeenCalledWith('/api/music/spotify/connect?returnUrl=%2Fhost');
  });

  it('fetches /api/music/spotify/playlists when linked and submits selectedSpotifyPlaylistId to gameHubClient.createRoom', async () => {
    const providers: MusicProviderInfo[] = [
      { providerType: 'local', displayName: 'Built-in Demo Pack', configured: true, connected: true },
      { providerType: 'spotify', displayName: 'Spotify Premium', configured: true, connected: true },
    ];
    const playlists: SpotifyPlaylistSummary[] = [
      { id: 'pl-90s', name: '90s Road Trip', trackCount: 42, ownerName: 'DJ Host' },
      { id: 'pl-rock', name: 'Classic Rock Anthems', trackCount: 65, ownerName: 'DJ Host' },
    ];

    const fetchMock = vi.fn(async (url: string, init?: RequestInit) => {
      if (url === '/api/music/providers') {
        return new Response(JSON.stringify(providers), { status: 200 });
      }
      if (url === '/api/music/spotify/playlists') {
        return new Response(JSON.stringify(playlists), { status: 200 });
      }
      if (url === '/api/music/spotify/disconnect' && init?.method === 'DELETE') {
        return new Response(null, { status: 204 });
      }
      return new Response(JSON.stringify({}), { status: 404 });
    });
    vi.stubGlobal('fetch', fetchMock);

    const createRoomSpy = vi
      .spyOn(gameHubClient, 'createRoom')
      .mockResolvedValue({ roomCode: 'SPOT', hostToken: 'host-tok-99' });

    const { html, exposed } = await renderHostViewForTest('/host?spotifyConnected=1');

    expect(fetchMock).toHaveBeenCalledWith(
      '/api/music/providers',
      expect.objectContaining({ credentials: 'include' }),
    );
    expect(fetchMock).toHaveBeenCalledWith(
      '/api/music/spotify/playlists',
      expect.objectContaining({ credentials: 'include' }),
    );

    expect(html).toContain('Spotify Premium connected!');
    expect(html).toContain('Spotify Connected');
    expect(html).toContain('id="spotifyPlaylistSelect"');
    expect(html).toContain('90s Road Trip (42 tracks)');
    expect(html).toContain('Classic Rock Anthems (65 tracks)');
    expect(exposed.selectedSpotifyPlaylistId.value).toBe('pl-90s');

    exposed.selectedSpotifyPlaylistId.value = 'pl-rock';
    await exposed.handleCreateRoom();

    expect(createRoomSpy).toHaveBeenCalledTimes(1);
    expect(createRoomSpy).toHaveBeenCalledWith('DJ Host', 10, 'spotify', 'pl-rock');
  });

  it('shows query error banner for ?spotifyError and disconnects via DELETE /api/music/spotify/disconnect', async () => {
    const providers: MusicProviderInfo[] = [
      { providerType: 'spotify', displayName: 'Spotify Premium', configured: true, connected: true },
    ];
    const fetchMock = vi.fn(async (url: string, init?: RequestInit) => {
      if (url === '/api/music/providers') {
        return new Response(JSON.stringify(providers), { status: 200 });
      }
      if (url === '/api/music/spotify/playlists') {
        return new Response(
          JSON.stringify([{ id: 'pl-1', name: 'Mix', trackCount: 10 }]),
          { status: 200 },
        );
      }
      if (url === '/api/music/spotify/disconnect' && init?.method === 'DELETE') {
        return new Response(null, { status: 204 });
      }
      return new Response(JSON.stringify({}), { status: 404 });
    });
    vi.stubGlobal('fetch', fetchMock);

    const { html, exposed } = await renderHostViewForTest('/host?spotifyError=access_denied');

    expect(html).toContain('Spotify authorization was cancelled');
    expect(exposed.spotifyConnected.value).toBe(true);

    await exposed.handleDisconnectSpotify();

    const disconnectCall = fetchMock.mock.calls.find(
      ([url]) => url === '/api/music/spotify/disconnect',
    );
    expect(disconnectCall).toBeDefined();
    const [, disconnectInit] = disconnectCall as [string, RequestInit];
    expect(disconnectInit.method).toBe('DELETE');
    expect(disconnectInit.credentials).toBe('include');
    expect((disconnectInit.headers as Headers).get('X-Requested-With')).toBe('fetch');
    expect(exposed.spotifyConnected.value).toBe(false);
    expect(exposed.spotifyPlaylists.value).toEqual([]);
    expect(exposed.selectedSpotifyPlaylistId.value).toBe('');
  });

  it('maps unknown ?spotifyError values to a static fallback banner without rendering arbitrary text', async () => {
    const providers: MusicProviderInfo[] = [
      { providerType: 'spotify', displayName: 'Spotify Premium', configured: true, connected: false },
    ];
    vi.stubGlobal(
      'fetch',
      vi.fn(async (url: string) => {
        if (url === '/api/music/providers') {
          return new Response(JSON.stringify(providers), { status: 200 });
        }
        return new Response(JSON.stringify({}), { status: 404 });
      }),
    );

    const { html } = await renderHostViewForTest('/host?spotifyError=Please%20click%20evil%20link');

    expect(html).toContain('Unable to link Spotify account. Please try again.');
    expect(html).not.toContain('Please click evil link');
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
    expect(html).toContain('bi-shuffle');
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

describe('Card 014 paginated lobby roster and clean reveal-only playing screen', () => {
  beforeEach(() => {
    setActivePinia(createPinia());
    vi.stubGlobal('localStorage', new MemoryStorage());
    vi.stubGlobal('sessionStorage', new MemoryStorage());
  });

  afterEach(() => {
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
  });

  it('renders PaginatedLobbyRoster with total count, global offset ranks, and page controls', async () => {
    const page2Players: PlayerSummaryDto[] = Array.from({ length: 10 }, (_, idx) => ({
      playerId: `p-${idx + 11}`,
      displayName: `Player ${idx + 11}`,
      totalScore: 0,
      lastRoundPoints: null,
      isRegistered: idx % 2 === 0,
    }));

    const app = createSSRApp({
      render: () =>
        h(PaginatedLobbyRoster, {
          players: page2Players,
          totalCount: 25,
          page: 2,
          totalPages: 3,
          pageSize: 10,
        }),
    });

    const html = await renderToString(app);
    expect(html).toContain('Joined Players');
    expect(html).toContain('25');
    expect(html).toContain('2 / 3');
    expect(html).toContain('#11');
    expect(html).toContain('Player 11');
    expect(html).toContain('Player 20');
    expect(html).toContain('Previous players page');
    expect(html).toContain('Next players page');
  });

  it('prevents stale out-of-order getRoomPlayersPage responses from overwriting newer page selection in HostView', async () => {
    let resolvePage1!: (value: {
      roomCode: string;
      totalCount: number;
      page: number;
      pageSize: number;
      totalPages: number;
      players: PlayerSummaryDto[];
    }) => void;

    const getRoomPlayersPageSpy = vi
      .spyOn(gameHubClient, 'getRoomPlayersPage')
      .mockImplementationOnce(
        () =>
          new Promise((resolve) => {
            resolvePage1 = resolve;
          }),
      )
      .mockResolvedValueOnce({
        roomCode: 'DEMO',
        totalCount: 20,
        page: 2,
        pageSize: 12,
        totalPages: 2,
        players: [
          {
            playerId: 'p-13',
            displayName: 'Page2Player',
            totalScore: 0,
            lastRoundPoints: null,
            isRegistered: false,
          },
        ],
      });

    const pinia = createPinia();
    setActivePinia(pinia);
    const activeAuth = useAuthStore();
    activeAuth.initialized = true;
    activeAuth.user = {
      userId: '11111111-1111-4111-8111-111111111111',
      displayName: 'DJ Host',
      avatarUrl: null,
      isAdmin: false,
    };

    const r = createTestRouter('/host');
    await r.isReady();

    let exposed!: {
      roomCode: { value: string | null };
      status: { value: number };
      lobbyPlayersPage: { value: PlayerSummaryDto[] };
      lobbyPage: { value: number };
      loadLobbyPlayersPage: (requestedPage?: number) => Promise<void>;
    };

    const hostApp = createSSRApp({ render: () => h(HostView) });
    hostApp.use(pinia);
    hostApp.use(r);
    hostApp.mixin({
      created(this: { $: ComponentInternalInstance }) {
        if (this.$.type === HostView) {
          exposed = this.$.exposed as unknown as typeof exposed;
          exposed.roomCode.value = 'DEMO';
          exposed.status.value = 0; // RoomStatus.Lobby
        }
      },
    });
    await renderToString(hostApp);

    const p1Promise = exposed.loadLobbyPlayersPage(1);
    const p2Promise = exposed.loadLobbyPlayersPage(2);
    await p2Promise;

    resolvePage1({
      roomCode: 'DEMO',
      totalCount: 20,
      page: 1,
      pageSize: 12,
      totalPages: 2,
      players: [
        {
          playerId: 'p-1',
          displayName: 'StalePage1Player',
          totalScore: 0,
          lastRoundPoints: null,
          isRegistered: false,
        },
      ],
    });
    await p1Promise;

    expect(getRoomPlayersPageSpy).toHaveBeenCalledTimes(2);
    expect(exposed.lobbyPage.value).toBe(2);
    expect(exposed.lobbyPlayersPage.value[0]?.displayName).toBe('Page2Player');
  });

  it('keeps HostView active playing screen dedicated to reveal boards without Top Standings or Live Solve Feed', async () => {
    const pinia = createPinia();
    setActivePinia(pinia);
    const activeAuth = useAuthStore();
    activeAuth.initialized = true;
    activeAuth.user = {
      userId: '11111111-1111-4111-8111-111111111111',
      displayName: 'DJ Host',
      avatarUrl: null,
      isAdmin: false,
    };

    const r = createTestRouter('/host');
    await r.isReady();

    const hostApp = createSSRApp({ render: () => h(HostView) });
    hostApp.use(pinia);
    hostApp.use(r);
    hostApp.mixin({
      created(this: { $: ComponentInternalInstance }) {
        if (this.$.type === HostView) {
          const exposed = this.$.exposed as unknown as {
            roomCode: { value: string | null };
            status: { value: number };
            currentTitleMask: { value: string };
            currentArtistMask: { value: string };
          };
          exposed.roomCode.value = 'DEMO';
          exposed.status.value = 2; // RoomStatus.Playing
          exposed.currentTitleMask.value = '____ ____';
          exposed.currentArtistMask.value = '______';
        }
      },
    });

    const html = await renderToString(hostApp);
    expect(html).toContain('Live Player Reveal Board');
    expect(html).not.toContain('Top Standings');
    expect(html).not.toContain('Live Solve Feed');
  });
});
