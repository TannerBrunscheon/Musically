import { createPinia, setActivePinia } from 'pinia';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { MemoryStorage } from '@/__tests__/helpers/memoryStorage';
import { renderHostSetupForTest } from '@/__tests__/helpers/ssrRenderHelpers';
import { gameHubClient } from '@/services/gameHubClient';
import {
  type MusicProviderInfo,
  ScoringMode,
  type SpotifyPlaylistSummary,
} from '@/types/game';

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

    const { html, exposed } = await renderHostSetupForTest('/host', { selectSpotify: true });

    expect(html).toContain('Connect Spotify Premium');
    expect(html).toContain('Round Playlists');
    expect(html).not.toContain('setupCustomizePerRound');
    expect(html).toMatch(/<button[^>]*disabled[^>]*>(?:(?!<\/button>)[\s\S])*Create Room/);
    expect(exposed.spotifyConfigured.value).toBe(true);
    expect(exposed.spotifyConnected.value).toBe(false);

    exposed.handleConnectSpotify();
    expect(assignMock).toHaveBeenCalledWith('/api/music/spotify/connect?returnUrl=%2Fhost');
  });

  it('fetches /api/music/spotify/playlists when linked and requires a Spotify playlist per round before calling createGameRoom', async () => {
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
      .spyOn(gameHubClient.host, 'createGameRoom')
      .mockResolvedValue({ roomCode: 'SPOT', hostToken: 'host-tok-99' });

    const { html, exposed } = await renderHostSetupForTest('/host?spotifyConnected=1');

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
    expect(html).toContain('Round Playlists');
    expect(html).toContain('Select a playlist...');
    expect(html).not.toContain('id="spotifyPlaylistSelect"');
    expect(html).toContain('90s Road Trip (42 tracks)');
    expect(html).toContain('Classic Rock Anthems (65 tracks)');
    expect(html).toMatch(/<button[^>]*disabled[^>]*>(?:(?!<\/button>)[\s\S])*Create Room/);

    exposed.perRoundOverrides.value = {
      1: { providerType: 'spotify', externalPlaylistId: 'pl-rock', songsPerRound: 5 },
      2: { providerType: 'spotify', externalPlaylistId: 'pl-90s', songsPerRound: 5 },
      3: { providerType: 'spotify', externalPlaylistId: 'pl-rock', songsPerRound: 5 },
    };
    await exposed.handleCreateRoom();

    expect(createGameRoomSpy).toHaveBeenCalledTimes(1);
    expect(createGameRoomSpy).toHaveBeenCalledWith(
      'DJ Host',
      3,
      5,
      'spotify',
      'pl-rock',
      [
        expect.objectContaining({
          roundNumber: 1,
          providerType: 'spotify',
          externalPlaylistId: 'pl-rock',
          playlistName: 'Classic Rock Anthems',
          songsPerRound: 5,
        }),
        expect.objectContaining({
          roundNumber: 2,
          providerType: 'spotify',
          externalPlaylistId: 'pl-90s',
          playlistName: '90s Road Trip',
          songsPerRound: 5,
        }),
        expect.objectContaining({
          roundNumber: 3,
          providerType: 'spotify',
          externalPlaylistId: 'pl-rock',
          playlistName: 'Classic Rock Anthems',
          songsPerRound: 5,
        }),
      ],
      ScoringMode.Absolute,
      false,
      expect.objectContaining({
        autoAdvanceEnabled: false,
        summaryDurationMs: 10000,
        scoreboardRevealIntervalMs: 1500,
      }),
      expect.objectContaining({
        competitionFormat: 0,
        maxTeamSize: 6,
      }),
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

    const { html, exposed } = await renderHostSetupForTest('/host?spotifyError=access_denied');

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

    const { html } = await renderHostSetupForTest('/host?spotifyError=Please%20click%20evil%20link');

    expect(html).toContain('Unable to link Spotify account. Please try again.');
    expect(html).not.toContain('Please click evil link');
  });
});
