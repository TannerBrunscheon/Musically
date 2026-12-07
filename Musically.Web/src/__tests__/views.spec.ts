import { createPinia, setActivePinia } from 'pinia';
import { type ComponentInternalInstance, createSSRApp, h } from 'vue';
import { createMemoryHistory, createRouter } from 'vue-router';
import { renderToString } from 'vue/server-renderer';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import App from '@/App.vue';
import ChunkedLeaderboardReveal from '@/components/ChunkedLeaderboardReveal.vue';
import HostAdminMonitorPanel from '@/components/host/HostAdminMonitorPanel.vue';
import HostLobbyPanel from '@/components/host/HostLobbyPanel.vue';
import HostModerationPanel from '@/components/host/HostModerationPanel.vue';
import HostPerRoundPlaylists from '@/components/host/HostPerRoundPlaylists.vue';
import HostQueueEditorPanel from '@/components/host/HostQueueEditorPanel.vue';
import HostSettingsPanel from '@/components/host/HostSettingsPanel.vue';
import HostSetupPanel from '@/components/host/HostSetupPanel.vue';
import LeaderboardPanel from '@/components/LeaderboardPanel.vue';
import PaginatedLobbyRoster from '@/components/PaginatedLobbyRoster.vue';
import RevealBoard from '@/components/RevealBoard.vue';
import { routes } from '@/router';
import { gameHubClient } from '@/services/gameHubClient';
import { useAuthStore } from '@/stores/useAuthStore';
import {
  type MusicProviderInfo,
  type PlayerSummaryDto,
  RoomStatus,
  ScoringMode,
  type SpotifyPlaylistSummary,
  SummaryKind,
} from '@/types/game';
import HomeView from '@/views/HomeView.vue';
import HostView from '@/views/HostView.vue';
import PlayerView from '@/views/PlayerView.vue';
import ProfileView from '@/views/ProfileView.vue';
import StageView from '@/views/StageView.vue';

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
  handleCreateRoom: () => Promise<void> | void;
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
      if (this.$.type === HostSetupPanel) {
        hostExposed = this.$.exposed as unknown as HostViewExposed;
        if (options.selectSpotify) {
          hostExposed.providerTypeInput.value = 'spotify';
        }
      }
    },
  });

  const html = await renderToString(app);
  if (!hostExposed) {
    throw new Error('Expected HostSetupPanel instance to be captured during render.');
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

    const createGameRoomSpy = vi
      .spyOn(gameHubClient, 'createGameRoom')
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

    expect(createGameRoomSpy).toHaveBeenCalledTimes(1);
    expect(createGameRoomSpy).toHaveBeenCalledWith(
      'DJ Host',
      3,
      5,
      'spotify',
      'pl-rock',
      null,
      ScoringMode.Absolute,
    );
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

  it('renders HostView as private Host Admin Console with Stage controls, real song monitor, transport, and Live Solve Feed', async () => {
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
            displayToken: { value: string | null };
            status: { value: number };
            currentTitleMask: { value: string };
            currentArtistMask: { value: string };
            hostActiveSong: { value: unknown };
            liveSolveFeed: { value: unknown[] };
          };
          exposed.roomCode.value = 'DEMO';
          exposed.displayToken.value = 'stage-tok-1';
          exposed.status.value = RoomStatus.Playing;
          exposed.currentTitleMask.value = '____ ____';
          exposed.currentArtistMask.value = '______';
          exposed.hostActiveSong.value = {
            roundId: 'r-1',
            cleanTitle: 'Midnight Skyline',
            rawTitle: 'Midnight Skyline (Remastered)',
            artistName: 'Sample Quartet',
            albumArtUrl: null,
            providerType: 'local',
            gameRoundNumber: 1,
            songNumber: 1,
            effectiveSongsInRound: 5,
          };
          exposed.liveSolveFeed.value = [
            {
              id: 's-1',
              playerId: 'p-1',
              displayName: 'Alice',
              target: 'title',
              pointsAwarded: 450,
              totalScore: 450,
              solveTimeMs: 4200,
              fullySolved: false,
            },
          ];
        }
      },
    });

    const html = await renderToString(hostApp);
    expect(html).toContain('Open Stage Display');
    expect(html).toContain('Copy Stage Link');
    expect(html).toContain('Regenerate Display Link');
    expect(html).toContain('Settings');
    expect(html).not.toContain('Managed by OS');
    expect(html).toContain('Now Playing');
    expect(html).toContain('Midnight Skyline');
    expect(html).toContain('Sample Quartet');
    expect(html).toContain('Pause');
    expect(html).toContain('Skip Song');
    expect(html).toContain('Live Solve Feed');
    expect(html).toContain('Alice');
    expect(html).toContain('Current Top Standings');
    expect(html).not.toContain('badge text-bg-');
  });

  it('uses restrained ms-choice-card buttons in HostSetupPanel and renders working per-round dropdowns in HostPerRoundPlaylists', async () => {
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

    const setupApp = createSSRApp({
      render: () =>
        h(HostSetupPanel, {
          authDisplayName: 'DJ Host',
          errorMessage: null,
          busyAction: false,
        }),
    });
    setupApp.use(pinia);
    setupApp.use(r);
    const setupHtml = await renderToString(setupApp);
    expect(setupHtml).toContain('ms-choice-card');
    expect(setupHtml).toContain('End Song Early When All Solve');
    expect(setupHtml).toContain('Stage Leaderboard Reveal Speed');
    expect(setupHtml).toContain('Instant');
    expect(setupHtml).toContain('Fast (1s)');
    expect(setupHtml).toContain('Normal (1.5s)');
    expect(setupHtml).toContain('Dramatic (2s)');
    expect(setupHtml).not.toContain('btn-outline-warning');
    expect(setupHtml).not.toContain('btn-outline-light');

    const perRoundUnlinkedApp = createSSRApp({
      render: () =>
        h(HostPerRoundPlaylists, {
          customizePerRound: true,
          perRoundOverrides: {},
          totalRoundsCount: 2,
          songsPerRoundCount: 5,
          defaultProvider: 'local',
          defaultPlaylistId: '',
          spotifyConfigured: false,
          spotifyConnected: false,
          spotifyPlaylists: [],
        }),
    });
    const unlinkedHtml = await renderToString(perRoundUnlinkedApp);
    expect(unlinkedHtml).toContain('Only Built-in Demo Pack is available on this server');
    expect(unlinkedHtml).toContain('Round 1');
    expect(unlinkedHtml).toContain('roundSongs-1');
    expect(unlinkedHtml).not.toContain('btn-warning');

    const perRoundLinkedApp = createSSRApp({
      render: () =>
        h(HostPerRoundPlaylists, {
          customizePerRound: true,
          perRoundOverrides: { 2: { providerType: 'spotify', externalPlaylistId: 'pl-2', songsPerRound: 4 } },
          totalRoundsCount: 2,
          songsPerRoundCount: 5,
          defaultProvider: 'spotify',
          defaultPlaylistId: 'pl-1',
          spotifyConfigured: true,
          spotifyConnected: true,
          spotifyPlaylists: [
            { id: 'pl-1', name: '90s Hits', trackCount: 25 },
            { id: 'pl-2', name: 'Indie Mix', trackCount: 3 },
          ],
        }),
    });
    const linkedHtml = await renderToString(perRoundLinkedApp);
    expect(linkedHtml).toContain('90s Hits (25 tracks)');
    expect(linkedHtml).toContain('Indie Mix (3 tracks)');
    expect(linkedHtml).toContain('Playlist has 3 songs; Round 2 will cap cleanly to 3 songs.');
  });

  it('renders ChunkedLeaderboardReveal immediate vs animated initial state cleanly', async () => {
    const players: PlayerSummaryDto[] = Array.from({ length: 23 }, (_, idx) => ({
      playerId: `p-${idx + 1}`,
      displayName: `Player_${idx + 1}`,
      totalScore: (23 - idx) * 100,
      lastRoundPoints: 100,
      isRegistered: false,
    }));

    const immediateApp = createSSRApp({
      render: () =>
        h(ChunkedLeaderboardReveal, {
          players,
          title: 'Overall Game Standings',
          immediate: true,
          showPodiumOnComplete: true,
        }),
    });
    const immediateHtml = await renderToString(immediateApp);
    expect(immediateHtml).toContain('Overall Game Standings');
    expect(immediateHtml).toContain('Player_1');
    expect(immediateHtml).toContain('Player_23');
    expect(immediateHtml).toContain('#1 Winner');
  });

  it('renders compact dual scoreboards on HostView during SongSummary with Next Song controls', async () => {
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

    const songBoard: PlayerSummaryDto[] = [
      { playerId: 'p1', displayName: 'Alice', totalScore: 950, lastRoundPoints: 950, isRegistered: false },
      { playerId: 'p2', displayName: 'Bob', totalScore: 700, lastRoundPoints: 700, isRegistered: false },
    ];
    const roundBoard: PlayerSummaryDto[] = [
      { playerId: 'p1', displayName: 'Alice', totalScore: 1850, lastRoundPoints: 950, isRegistered: false },
      { playerId: 'p2', displayName: 'Bob', totalScore: 1200, lastRoundPoints: 700, isRegistered: false },
    ];

    const hostApp = createSSRApp({ render: () => h(HostView) });
    hostApp.use(pinia);
    hostApp.use(r);
    hostApp.mixin({
      created(this: { $: ComponentInternalInstance }) {
        if (this.$.type === HostView) {
          const exposed = this.$.exposed as unknown as {
            roomCode: { value: string | null };
            status: { value: number };
            gameRoundNumber: { value: number };
            songNumber: { value: number };
            effectiveSongsInRound: { value: number };
            fullScoreboards: { value: unknown };
          };
          exposed.roomCode.value = 'DUAL';
          exposed.status.value = RoomStatus.SongSummary;
          exposed.gameRoundNumber.value = 1;
          exposed.songNumber.value = 1;
          exposed.effectiveSongsInRound.value = 5;
          exposed.fullScoreboards.value = {
            roomCode: 'DUAL',
            summaryKind: SummaryKind.Song,
            gameRoundNumber: 1,
            totalGameRounds: 3,
            songNumber: 1,
            effectiveSongsInRound: 5,
            scoringMode: ScoringMode.Absolute,
            primaryTitle: 'Song 1 Results',
            secondaryTitle: 'Round 1 Standings (Song 1/5)',
            primaryLeaderboard: songBoard,
            secondaryLeaderboard: roundBoard,
          };
        }
      },
    });

    const html = await renderToString(hostApp);
    expect(html).toContain('Song 1 Results');
    expect(html).toContain('Round 1 Standings (Song 1/5)');
    expect(html).toContain('Next Song (2 / 5)');
    expect(html).toContain('Reveal All');
    expect(html).toContain('1,850 pts');
    expect(html).toContain('1,200 pts');
    expect(html).toContain('950 pts');
  });

  it('hides global navbar on /stage/:roomCode and renders StageView across Lobby, Active Play, Summary, and Revoked states', async () => {
    const pinia = createPinia();
    setActivePinia(pinia);

    // 1) App hides navbar on /stage/:roomCode route
    const stageRouter = createTestRouter('/stage/DEMO?dt=tok-1');
    await stageRouter.isReady();
    expect(stageRouter.currentRoute.value.name).toBe('stage');
    expect(stageRouter.currentRoute.value.meta.hideNavbar).toBe(true);

    const appShell = createSSRApp({ render: () => h(App) });
    appShell.use(pinia);
    appShell.use(stageRouter);
    const shellHtml = await renderToString(appShell);
    expect(shellHtml).not.toContain('id="mainNavbar"');

    // 2) StageView Lobby renders Room Code, join URL, and roster with zero host buttons
    const lobbyStageApp = createSSRApp({ render: () => h(StageView) });
    lobbyStageApp.use(pinia);
    lobbyStageApp.use(stageRouter);
    lobbyStageApp.mixin({
      created(this: { $: ComponentInternalInstance }) {
        if (this.$.type === StageView) {
          const exposed = this.$.exposed as unknown as {
            roomCode: { value: string | null };
            connected: { value: boolean };
            status: { value: number };
            lobbyPlayersPage: { value: PlayerSummaryDto[] };
          };
          exposed.roomCode.value = 'DEMO';
          exposed.connected.value = true;
          exposed.status.value = RoomStatus.Lobby;
          exposed.lobbyPlayersPage.value = [
            { playerId: 'p-1', displayName: 'StageGuest', totalScore: 0, lastRoundPoints: null, isRegistered: false },
          ];
        }
      },
    });
    const lobbyHtml = await renderToString(lobbyStageApp);
    expect(lobbyHtml).toContain('DEMO');
    expect(lobbyHtml).toContain('StageGuest');
    expect(lobbyHtml).not.toContain('Enable Audio');
    expect(lobbyHtml).not.toContain('Regenerate Display Link');

    // 3) StageView Active Play shows clean Title+Artist reveal boards with ZERO standings/solve feed/admin buttons
    const playStageApp = createSSRApp({ render: () => h(StageView) });
    playStageApp.use(pinia);
    playStageApp.use(stageRouter);
    playStageApp.mixin({
      created(this: { $: ComponentInternalInstance }) {
        if (this.$.type === StageView) {
          const exposed = this.$.exposed as unknown as {
            roomCode: { value: string | null };
            connected: { value: boolean };
            status: { value: number };
            currentTitleMask: { value: string };
            currentArtistMask: { value: string };
          };
          exposed.roomCode.value = 'DEMO';
          exposed.connected.value = true;
          exposed.status.value = RoomStatus.Playing;
          exposed.currentTitleMask.value = 'M_______ S______';
          exposed.currentArtistMask.value = 'S_____ Q______';
        }
      },
    });
    const playHtml = await renderToString(playStageApp);
    expect(playHtml).toContain('Guess the Song Title');
    expect(playHtml).toContain('Stage song title reveal board');
    expect(playHtml).not.toContain('Live Solve Feed');
    expect(playHtml).not.toContain('Top Standings');
    expect(playHtml).not.toContain('Skip Song');

    // 4) StageView SongSummary renders bottom-up chunked dual scoreboards with zero mutation buttons
    const summaryStageApp = createSSRApp({ render: () => h(StageView) });
    summaryStageApp.use(pinia);
    summaryStageApp.use(stageRouter);
    summaryStageApp.mixin({
      created(this: { $: ComponentInternalInstance }) {
        if (this.$.type === StageView) {
          const exposed = this.$.exposed as unknown as {
            roomCode: { value: string | null };
            connected: { value: boolean };
            status: { value: number };
            fullScoreboards: { value: unknown };
          };
          exposed.roomCode.value = 'DUAL';
          exposed.connected.value = true;
          exposed.status.value = RoomStatus.SongSummary;
          exposed.fullScoreboards.value = {
            roomCode: 'DUAL',
            summaryKind: SummaryKind.Song,
            gameRoundNumber: 1,
            totalGameRounds: 3,
            songNumber: 1,
            effectiveSongsInRound: 5,
            scoringMode: ScoringMode.Absolute,
            primaryTitle: 'Song 1 Results',
            secondaryTitle: 'Round 1 Standings (Song 1/5)',
            primaryLeaderboard: [
              { playerId: 'p1', displayName: 'Alice', totalScore: 950, lastRoundPoints: 950, isRegistered: false },
              { playerId: 'p2', displayName: 'Bob', totalScore: 700, lastRoundPoints: 700, isRegistered: false },
            ],
            secondaryLeaderboard: [
              { playerId: 'p1', displayName: 'Alice', totalScore: 1850, lastRoundPoints: 950, isRegistered: false },
              { playerId: 'p2', displayName: 'Bob', totalScore: 1200, lastRoundPoints: 700, isRegistered: false },
            ],
          };
        }
      },
    });
    const summaryHtml = await renderToString(summaryStageApp);
    expect(summaryHtml).toContain('Song 1 Results');
    // Strictly read-only bottom-up Stage reveal: starts at #2 (Bob) without any interactive controls, speed buttons, reveal status, or tags
    expect(summaryHtml).toContain('Bob');
    expect(summaryHtml).not.toContain('Revealing');
    expect(summaryHtml).not.toContain('Reveal All');
    expect(summaryHtml).not.toContain('Full Board Revealed');
    expect(summaryHtml).not.toContain('1.5s');
    expect(summaryHtml).not.toContain('Next Song');
    expect(summaryHtml).not.toContain('Finish Game');

    // When Host triggers Reveal All (ScoreboardRevealCompleted -> scoreboardRevealed = true), Stage reveals all rows immediately
    const revealedStageApp = createSSRApp({ render: () => h(StageView) });
    revealedStageApp.use(pinia);
    revealedStageApp.use(stageRouter);
    revealedStageApp.mixin({
      created(this: { $: ComponentInternalInstance }) {
        if (this.$.type === StageView) {
          const exposed = this.$.exposed as unknown as {
            roomCode: { value: string | null };
            connected: { value: boolean };
            status: { value: RoomStatus };
            scoreboardRevealed: { value: boolean };
            fullScoreboards: { value: unknown };
          };
          exposed.roomCode.value = 'DEMO';
          exposed.connected.value = true;
          exposed.status.value = RoomStatus.RoundSummary;
          exposed.scoreboardRevealed.value = true;
          exposed.fullScoreboards.value = {
            roomCode: 'DEMO',
            summaryKind: SummaryKind.Round,
            gameRoundNumber: 1,
            totalGameRounds: 3,
            songNumber: 5,
            effectiveSongsInRound: 5,
            scoringMode: ScoringMode.Relative,
            primaryTitle: 'Round 1 Results',
            secondaryTitle: 'Overall Game Standings',
            primaryLeaderboard: [
              { playerId: 'p1', displayName: 'Alice', totalScore: 1000, lastRoundPoints: 1000, isRegistered: false },
              { playerId: 'p2', displayName: 'Bob', totalScore: 700, lastRoundPoints: 700, isRegistered: false },
            ],
            secondaryLeaderboard: [
              { playerId: 'p1', displayName: 'Alice', totalScore: 1850, lastRoundPoints: 1000, isRegistered: false },
              { playerId: 'p2', displayName: 'Bob', totalScore: 1200, lastRoundPoints: 700, isRegistered: false },
            ],
          };
        }
      },
    });
    const revealedStageHtml = await renderToString(revealedStageApp);
    expect(revealedStageHtml).toContain('Alice');
    expect(revealedStageHtml).toContain('Bob');
    expect(revealedStageHtml).not.toContain('Reveal All');

    // 5) StageView Revoked state displays clear revoked message
    const revokedStageApp = createSSRApp({ render: () => h(StageView) });
    revokedStageApp.use(pinia);
    revokedStageApp.use(stageRouter);
    revokedStageApp.mixin({
      created(this: { $: ComponentInternalInstance }) {
        if (this.$.type === StageView) {
          const exposed = this.$.exposed as unknown as {
            revoked: { value: boolean };
          };
          exposed.revoked.value = true;
        }
      },
    });
    const revokedHtml = await renderToString(revokedStageApp);
    expect(revokedHtml).toContain('Stage Display Link Revoked');
  });

  it('renders PlayerView immediate dual scoreboards during SongSummary and RoundSummary with no reveal delay', async () => {
    const pinia = createPinia();
    setActivePinia(pinia);

    const r = createTestRouter('/play/DUAL');
    await r.isReady();

    const songBoard: PlayerSummaryDto[] = Array.from({ length: 18 }, (_, idx) => ({
      playerId: `sp-${idx + 1}`,
      displayName: `SongPlayer_${idx + 1}`,
      totalScore: (18 - idx) * 50,
      lastRoundPoints: (18 - idx) * 50,
      isRegistered: false,
    }));
    const roundBoard: PlayerSummaryDto[] = Array.from({ length: 18 }, (_, idx) => ({
      playerId: `rp-${idx + 1}`,
      displayName: `SongPlayer_${idx + 1}`,
      totalScore: (18 - idx) * 100,
      lastRoundPoints: (18 - idx) * 50,
      isRegistered: false,
    }));

    // Seed summary directly via PlayerView snapshot listener
    const { gameHubClient } = await import('@/services/gameHubClient');
    const getScoreboardsSpy = vi.spyOn(gameHubClient, 'getRoomScoreboards').mockResolvedValue({
      roomCode: 'DUAL',
      summaryKind: SummaryKind.Song,
      gameRoundNumber: 1,
      totalGameRounds: 3,
      songNumber: 2,
      effectiveSongsInRound: 5,
      scoringMode: ScoringMode.Absolute,
      primaryTitle: 'Song 2 Results',
      secondaryTitle: 'Round 1 Standings (Song 2/5)',
      primaryLeaderboard: songBoard,
      secondaryLeaderboard: roundBoard,
    });

    const playerApp = createSSRApp({ render: () => h(PlayerView) });
    playerApp.use(pinia);
    playerApp.use(r);
    playerApp.mixin({
      created(this: { $: ComponentInternalInstance }) {
        if (this.$.type === PlayerView) {
          const exposed = this.$.exposed as unknown as {
            joinedRoomCode: { value: string | null };
            joinedDisplayName: { value: string };
            status: { value: number };
            gameRoundNumber: { value: number };
            songNumber: { value: number };
            effectiveSongsInRound: { value: number };
            fullScoreboards: { value: unknown };
          };
          exposed.joinedRoomCode.value = 'DUAL';
          exposed.joinedDisplayName.value = 'SongPlayer_18';
          exposed.status.value = RoomStatus.SongSummary;
          exposed.gameRoundNumber.value = 1;
          exposed.songNumber.value = 2;
          exposed.effectiveSongsInRound.value = 5;
          exposed.fullScoreboards.value = {
            roomCode: 'DUAL',
            summaryKind: SummaryKind.Song,
            gameRoundNumber: 1,
            totalGameRounds: 3,
            songNumber: 2,
            effectiveSongsInRound: 5,
            scoringMode: ScoringMode.Absolute,
            primaryTitle: 'Song 2 Results',
            secondaryTitle: 'Round 1 Standings (Song 2/5)',
            primaryLeaderboard: songBoard,
            secondaryLeaderboard: roundBoard,
          };
        }
      },
    });

    const html = await renderToString(playerApp);
    expect(html).toContain('Song 2 Results');
    expect(html).toContain('Round 1 Standings (Song 2/5)');
    // All 18 players render immediately with zero reveal delay, including #18 beyond Top 15
    expect(html).toContain('SongPlayer_1');
    expect(html).toContain('SongPlayer_18');
    expect(html).toContain('#18');
    expect(getScoreboardsSpy).not.toHaveBeenCalled();
  });

  it('renders host-perspective letter tiles with revealed and ghosted hidden characters in HostAdminMonitorPanel', async () => {
    const app = createSSRApp({
      render: () =>
        h(HostAdminMonitorPanel, {
          status: RoomStatus.Playing,
          gameRoundNumber: 1,
          roundNumber: 1,
          totalRounds: 3,
          songNumber: 1,
          effectiveSongsInRound: 5,
          hasMoreSongsInRound: true,
          isFinalRound: false,
          timeRemainingMs: 42000,
          progressPercent: 30,
          currentTitleMask: '___rl_g__ B_ul_v__d',
          currentArtistMask: '_ch_ V_l__y',
          audioStatus: 'playing',
          hostActiveSong: {
            gameRoundNumber: 1,
            songNumber: 1,
            cleanTitle: 'Starlight Boulevard',
            artistName: 'Echo Valley',
            albumArtUrl: null,
            providerType: 'local',
          },
          liveSolveFeed: [],
          roundSummary: null,
          primaryBoardTitle: 'Song Results',
          secondaryBoardTitle: 'Round Standings',
          primaryBoardPlayers: [],
          secondaryBoardPlayers: [],
          topPlayers: [],
          summaryRemainingMs: 0,
          busyAction: false,
          autoAdvanceEnabled: true,
          summaryDelaySeconds: 10,
        }),
    });

    const html = await renderToString(app);
    expect(html).toContain('Visible on Stage &amp; Player Screens');
    expect(html).toContain('ms-host-hint-tile--revealed');
    expect(html).toContain('ms-host-hint-tile--hidden');
    expect(html).toContain('8/18');
    expect(html).toContain('5/10');
    expect(html).not.toContain('___rl_g__');
    // Duplicate auto-advance toggle moved out to Settings; read-only status strip remains
    expect(html).not.toContain('id="adminAutoAdvance"');
    expect(html).toContain('Auto-Advance on (10s hold)');
  });

  it('renders HostQueueEditorPanel grouped by round with locked indicators, upcoming controls, and unstarted-round playlist select', async () => {
    const app = createSSRApp({
      render: () =>
        h(HostQueueEditorPanel, {
          queue: {
            roomCode: 'QUE2',
            currentGameRoundNumber: 1,
            currentSongNumber: 1,
            rounds: [
              {
                gameRoundNumber: 1,
                providerType: 'local',
                externalPlaylistId: null,
                playlistName: 'Built-in Demo Pack',
                configuredSongsCount: 2,
                effectiveSongsCount: 2,
                isCappedToPlaylist: false,
                isStarted: true,
                isCompleted: false,
                remainingPoolTracksCount: 3,
                songs: [
                  {
                    songNumber: 1,
                    trackId: 't-1',
                    cleanTitle: 'Active Song',
                    artistName: 'Live Band',
                    albumArtUrl: null,
                    status: 'playing',
                  },
                  {
                    songNumber: 2,
                    trackId: 't-2',
                    cleanTitle: 'Next Up Track',
                    artistName: 'Future Artist',
                    albumArtUrl: null,
                    status: 'upcoming',
                  },
                ],
              },
              {
                gameRoundNumber: 2,
                providerType: 'spotify',
                externalPlaylistId: 'pl-90s',
                playlistName: '90s Throwbacks',
                configuredSongsCount: 1,
                effectiveSongsCount: 1,
                isCappedToPlaylist: false,
                isStarted: false,
                isCompleted: false,
                remainingPoolTracksCount: 0,
                songs: [
                  {
                    songNumber: 1,
                    trackId: 't-3',
                    cleanTitle: 'Nineties Classic',
                    artistName: 'Retro Crew',
                    albumArtUrl: null,
                    status: 'upcoming',
                  },
                ],
              },
            ],
          },
          loading: false,
          busy: false,
          errorMessage: null,
          spotifyConnected: true,
          spotifyPlaylists: [
            { id: 'pl-90s', name: '90s Throwbacks', trackCount: 40 },
            { id: 'pl-rock', name: 'Classic Rock', trackCount: 80 },
          ],
          searchRoundTracks: async () => [],
        }),
    });

    const html = await renderToString(app);
    expect(html).toContain('Upcoming Song Queue');
    expect(html).toContain('Round 1');
    expect(html).toContain('Round 2');
    expect(html).toContain('Now Playing');
    expect(html).toContain('Active Song');
    expect(html).toContain('Next Up Track');
    expect(html).toContain('Swap');
    expect(html).toContain('Remove song 2 from Round 1');
    expect(html).toContain('bi-trash3');
    expect(html).toContain('Each round must keep at least 1 song');
    expect(html).toContain('id="queue-count-r1"');
    expect(html).toContain('Shuffle songs in Round 1');
    expect(html).toContain('+ Add Song to Round 1');
    // Exhausted Round 2 shows clear inline note and disables adding duplicates
    expect(html).toContain('All songs from this playlist are already in this round.');
    // Unstarted Round 2 has playlist selector; started Round 1 does not
    expect(html).not.toContain('id="queue-playlist-r1"');
    expect(html).toContain('id="queue-playlist-r2"');
    expect(html).toContain('Classic Rock (80)');
  });

  it('renders HostModerationPanel with scores, solve status, moderation controls, and PlayerView kicked notice', async () => {
    const modApp = createSSRApp({
      render: () =>
        h(HostModerationPanel, {
          roster: {
            roomCode: 'MOD2',
            currentGameRoundNumber: 2,
            scoringMode: ScoringMode.Relative,
            totalCount: 2,
            page: 1,
            pageSize: 20,
            totalPages: 1,
            players: [
              {
                playerId: 'pub-alice',
                displayName: 'AliceLive',
                isRegistered: true,
                isConnected: true,
                currentSongScore: 450,
                currentRoundScore: 900,
                totalScore: 1850,
                hasSolvedTitle: true,
                hasSolvedArtist: true,
                roundScores: { '1': 800, '2': 900 },
              },
              {
                playerId: 'pub-bob',
                displayName: 'BobGuest',
                isRegistered: false,
                isConnected: false,
                currentSongScore: 0,
                currentRoundScore: 200,
                totalScore: 400,
                hasSolvedTitle: false,
                hasSolvedArtist: false,
                roundScores: { '1': 400, '2': 200 },
              },
            ],
          },
          status: RoomStatus.Playing,
          loading: false,
          busy: false,
          errorMessage: null,
          searchQuery: '',
        }),
    });

    const modHtml = await renderToString(modApp);
    expect(modHtml).toContain('Players &amp; Live Moderation');
    expect(modHtml).toContain('AliceLive');
    expect(modHtml).toContain('Title + Artist solved');
    expect(modHtml).toContain('1,850');
    expect(modHtml).toContain('BobGuest');
    expect(modHtml).toContain('Offline');
    expect(modHtml).toContain('Adjust Score');
    expect(modHtml).toContain('Kick AliceLive');
    expect(modHtml).not.toContain('playerSessionId');
    // Inline score adjustment panel is closed initially until Adjust Score is clicked
    expect(modHtml).not.toContain('Points amount');
    expect(modHtml).not.toContain('Subtract points from AliceLive');
    expect(modHtml).not.toContain('Add points to AliceLive');
    // Verify simplified inline editor renders only Round selector + Amount box + Minus / Plus buttons when opened
    const openModApp = createSSRApp({
      render: () =>
        h(HostModerationPanel, {
          roster: {
            roomCode: 'MOD2',
            currentGameRoundNumber: 2,
            scoringMode: ScoringMode.Relative,
            totalCount: 1,
            page: 1,
            pageSize: 20,
            totalPages: 1,
            players: [
              {
                playerId: 'pub-alice',
                displayName: 'AliceLive',
                isRegistered: true,
                isConnected: true,
                currentSongScore: 450,
                currentRoundScore: 900,
                totalScore: 1850,
                hasSolvedTitle: true,
                hasSolvedArtist: true,
                roundScores: { '1': 800, '2': 900 },
              },
            ],
          },
          status: RoomStatus.Playing,
          loading: false,
          busy: false,
          errorMessage: null,
          searchQuery: '',
        }),
    });
    openModApp.mixin({
      created(this: { $: ComponentInternalInstance }) {
        const setupState = this.$.setupState as Record<string, unknown> | undefined;
        if (setupState && 'editingPlayerId' in setupState) {
          setupState.editingPlayerId = 'pub-alice';
        }
      },
    });
    const openModHtml = await renderToString(openModApp);
    expect(openModHtml).toContain('adj-round-pub-alice');
    expect(openModHtml).toContain('Round 1 (800 pts)');
    expect(openModHtml).toContain('Round 2 (900 pts)');
    expect(openModHtml).toContain('Points amount');
    expect(openModHtml).toContain('value="100"');
    expect(openModHtml).toContain('step="1"');
    expect(openModHtml).not.toContain('step="50"');
    expect(openModHtml).toContain('Subtract points from AliceLive');
    expect(openModHtml).toContain('Add points to AliceLive');
    expect(openModHtml).not.toContain('Reason (optional)');
    expect(openModHtml).not.toContain('Apply Adjustment');

    // PlayerView renders "Removed from room" cleanly when kickedMessage is set
    const pinia = createPinia();
    setActivePinia(pinia);
    const r = createTestRouter('/play/MOD2');
    await r.isReady();

    const kickedPlayerApp = createSSRApp({ render: () => h(PlayerView) });
    kickedPlayerApp.use(pinia);
    kickedPlayerApp.use(r);
    kickedPlayerApp.mixin({
      created(this: { $: ComponentInternalInstance }) {
        if (this.$.type === PlayerView) {
          const exposed = this.$.exposed as unknown as {
            kickedMessage: { value: string | null };
          };
          exposed.kickedMessage.value = 'Removed from room';
        }
      },
    });
    const kickedHtml = await renderToString(kickedPlayerApp);
    expect(kickedHtml).toContain('Removed from room');
    expect(kickedHtml).toContain('Join Another Room');
  });

  it('renders HostSettingsPanel with preselected ms-choice-card--active states, auto-populated speaker default, dark-mode Lobby badge, and floating bottom-right Save bar on draft edit', async () => {
    const lobbySettingsApp = createSSRApp({
      render: () =>
        h(HostSettingsPanel, {
          status: RoomStatus.Lobby,
          busyAction: false,
          scoringMode: ScoringMode.Relative,
          endSongEarlyEnabled: true,
          autoAdvanceEnabled: true,
          summaryDelaySeconds: 12,
          scoreboardRevealIntervalMs: 0,
          playbackProvider: 'local',
          audioStatus: 'idle',
          canSelectSpeaker: true,
          outputDevices: [],
          selectedOutputDeviceId: 'default',
        }),
    });

    const lobbyHtml = await renderToString(lobbySettingsApp);
    expect(lobbyHtml).toContain('Live Audio &amp; Pacing');
    expect(lobbyHtml).toContain('System Default Speaker');
    expect(lobbyHtml).toContain('End Song Early When All Solved');
    expect(lobbyHtml).toContain('Auto-Advance Summary');
    expect(lobbyHtml).toContain('Stage Leaderboard Reveal Speed');
    expect(lobbyHtml).toContain('Instant');
    expect(lobbyHtml).toContain('Dramatic (2s)');
    expect(lobbyHtml).toContain('ms-choice-card--active');
    expect(lobbyHtml).toContain('Game Rules');
    expect(lobbyHtml).toContain('Editable in Lobby');
    expect(lobbyHtml).not.toContain('text-success-emphasis');
    expect(lobbyHtml).not.toContain('Per-Round Setup');
    expect(lobbyHtml).not.toContain('Save Changes');

    // Editing a draft shows the floating bottom-right Save bar
    const dirtySettingsApp = createSSRApp({
      render: () =>
        h(HostSettingsPanel, {
          status: RoomStatus.Lobby,
          busyAction: false,
          scoringMode: ScoringMode.Absolute,
          endSongEarlyEnabled: true,
          autoAdvanceEnabled: false,
          summaryDelaySeconds: 10,
          scoreboardRevealIntervalMs: 1500,
          playbackProvider: 'local',
          audioStatus: 'idle',
          canSelectSpeaker: true,
          outputDevices: [{ deviceId: 'hdmi-1', label: 'Living Room TV' }],
          selectedOutputDeviceId: 'hdmi-1',
        }),
    });
    dirtySettingsApp.mixin({
      created(this: { $: ComponentInternalInstance }) {
        const exposed = this.$.exposed as unknown as {
          draftScoringMode?: { value: ScoringMode };
          draftRevealIntervalMs?: { value: number };
        };
        if (exposed?.draftScoringMode && exposed?.draftRevealIntervalMs) {
          exposed.draftScoringMode.value = ScoringMode.Relative;
          exposed.draftRevealIntervalMs.value = 2000;
        }
      },
    });
    const dirtyHtml = await renderToString(dirtySettingsApp);
    expect(dirtyHtml).toContain('position-fixed bottom-0 end-0');
    expect(dirtyHtml).toContain('2 unsaved changes');
    expect(dirtyHtml).toContain('Discard');
    expect(dirtyHtml).toContain('Save Changes');

    const liveSettingsApp = createSSRApp({
      render: () =>
        h(HostSettingsPanel, {
          status: RoomStatus.Playing,
          busyAction: false,
          scoringMode: ScoringMode.Absolute,
          endSongEarlyEnabled: false,
          autoAdvanceEnabled: false,
          summaryDelaySeconds: 10,
          scoreboardRevealIntervalMs: 1500,
          playbackProvider: 'spotify',
          audioStatus: 'playing',
          canSelectSpeaker: false,
          outputDevices: [],
          selectedOutputDeviceId: 'default',
        }),
    });

    const liveHtml = await renderToString(liveSettingsApp);
    expect(liveHtml).toContain('Locked once Round 1 begins');
    expect(liveHtml).toContain('Managed by OS');
    expect(liveHtml).toContain('Manual advance active');

    const lobbyPanelHtml = await renderToString(
      createSSRApp({
        render: () =>
          h(HostLobbyPanel, {
            roomCode: 'SET1',
            joinUrl: 'http://localhost:5173/play/SET1',
            busyAction: false,
            players: [],
            activePlayerCount: 0,
            page: 1,
            totalPages: 1,
            pageSize: 10,
          }),
      }),
    );
    expect(lobbyPanelHtml).not.toContain('id="lobbyAutoAdvance"');
    expect(lobbyPanelHtml).toContain('Settings');
  });

  it('StageView renders full leaderboard rows immediately when scoreboardRevealIntervalMs is 0 (Instant)', async () => {
    const pinia = createPinia();
    setActivePinia(pinia);
    const router = createTestRouter('/stage/STG0?dt=tok');
    await router.isReady();

    const players: PlayerSummaryDto[] = Array.from({ length: 8 }, (_, idx) => ({
      playerId: `p-${idx + 1}`,
      displayName: `InstantPlayer_${idx + 1}`,
      totalScore: (8 - idx) * 100,
      lastRoundPoints: 100,
      isRegistered: false,
    }));

    const stageApp = createSSRApp({ render: () => h(StageView) });
    stageApp.use(pinia);
    stageApp.use(router);
    stageApp.mixin({
      created(this: { $: ComponentInternalInstance }) {
        if (this.$.type === StageView) {
          const exposed = this.$.exposed as unknown as {
            roomCode: { value: string | null };
            connected: { value: boolean };
            status: { value: RoomStatus };
            scoreboardRevealed: { value: boolean };
            scoreboardRevealIntervalMs: { value: number };
            fullScoreboards: {
              value: {
                roundSummary: {
                  title: string;
                  artist: string;
                  albumArtUrl: string | null;
                  primaryTitle: string;
                  secondaryTitle: string;
                  primaryTop: PlayerSummaryDto[];
                  secondaryTop: PlayerSummaryDto[];
                } | null;
              };
            };
          };
          exposed.roomCode.value = 'STG0';
          exposed.connected.value = true;
          exposed.status.value = RoomStatus.SongSummary;
          exposed.scoreboardRevealed.value = false;
          exposed.scoreboardRevealIntervalMs.value = 0;
          exposed.fullScoreboards.value = {
            roomCode: 'STG0',
            summaryKind: SummaryKind.Song,
            gameRoundNumber: 1,
            totalGameRounds: 3,
            songNumber: 1,
            effectiveSongsInRound: 5,
            scoringMode: ScoringMode.Absolute,
            primaryTitle: 'Song Results',
            secondaryTitle: 'Overall Standings',
            primaryLeaderboard: players,
            secondaryLeaderboard: players,
          } as unknown as typeof exposed.fullScoreboards.value;
        }
      },
    });

    const html = await renderToString(stageApp);
    // All 8 players render immediately even with scoreboardRevealed=false because reveal speed is Instant (0ms)
    expect(html).toContain('InstantPlayer_1');
    expect(html).toContain('InstantPlayer_8');
  });
});
