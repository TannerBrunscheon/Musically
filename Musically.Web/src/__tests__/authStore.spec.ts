import { createPinia, setActivePinia } from 'pinia';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { MemoryStorage } from '@/__tests__/helpers/memoryStorage';
import { normalizeLocalReturnUrl, useAuthStore } from '@/stores/useAuthStore';
import { PLAYER_SESSION_STORAGE_KEY } from '@/utils/sessionStorage';

describe('useAuthStore', () => {
  let localStore: MemoryStorage;
  let assignMock: ReturnType<typeof vi.fn>;
  let fetchMock: ReturnType<typeof vi.fn>;

  beforeEach(() => {
    setActivePinia(createPinia());
    localStore = new MemoryStorage();
    assignMock = vi.fn();
    fetchMock = vi.fn();
    vi.stubGlobal('localStorage', localStore);
    vi.stubGlobal('location', { assign: assignMock });
    vi.stubGlobal('fetch', fetchMock);
  });

  afterEach(() => {
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
  });

  it('validates local returnUrl and redirects login to /api/auth/login', () => {
    expect(normalizeLocalReturnUrl('/host?room=ABC')).toBe('/host?room=ABC');
    expect(normalizeLocalReturnUrl('https://evil.example/steal')).toBe('/');
    expect(normalizeLocalReturnUrl('//evil.example')).toBe('/');
    expect(normalizeLocalReturnUrl('/\\evil')).toBe('/');

    const store = useAuthStore();
    store.login('/host');
    expect(assignMock).toHaveBeenCalledWith('/api/auth/login?returnUrl=%2Fhost');

    store.login('//evil.example');
    expect(assignMock).toHaveBeenLastCalledWith('/api/auth/login?returnUrl=%2F');
  });

  it('fetches /api/auth/me, clears state on logout with CSRF header, restarts SignalR, and redirects', async () => {
    fetchMock.mockResolvedValueOnce(
      new Response(
        JSON.stringify({
          authenticated: true,
          userId: '11111111-1111-4111-8111-111111111111',
          displayName: 'Host User',
          avatarUrl: null,
          isAdmin: false,
        }),
        { status: 200 },
      ),
    );

    const store = useAuthStore();
    const user = await store.fetchMe();
    expect(user?.displayName).toBe('Host User');
    expect(store.isAuthenticated).toBe(true);

    const restartSpy = vi.fn(async () => {});
    fetchMock.mockResolvedValueOnce(
      new Response(
        JSON.stringify({
          loggedOut: true,
          endSessionUrl: 'https://auth.example.com/oidc/session/end',
        }),
        { status: 200 },
      ),
    );

    await store.logout(restartSpy);

    expect(fetchMock).toHaveBeenCalledTimes(2);
    const [logoutUrl, logoutInit] = fetchMock.mock.calls[1] as [string, RequestInit];
    expect(logoutUrl).toBe('/api/auth/logout');
    expect(logoutInit.method).toBe('POST');
    expect(logoutInit.credentials).toBe('include');
    expect((logoutInit.headers as Headers).get('X-Requested-With')).toBe('fetch');
    expect(store.isAuthenticated).toBe(false);
    expect(store.user).toBeNull();
    expect(restartSpy).toHaveBeenCalledTimes(1);
    expect(assignMock).toHaveBeenCalledWith('https://auth.example.com/oidc/session/end');
  });

  it('updates profile, loads stats, and claims guest history using UUIDv4 and CSRF headers', async () => {
    const store = useAuthStore();
    const validSessionId = '550e8400-e29b-41d4-a716-446655440000';
    localStore.setItem(PLAYER_SESSION_STORAGE_KEY, validSessionId);

    fetchMock
      .mockResolvedValueOnce(
        new Response(
          JSON.stringify({
            userId: '11111111-1111-4111-8111-111111111111',
            email: 'host@example.com',
            displayName: 'Updated Name',
            avatarUrl: null,
            isAdmin: false,
          }),
          { status: 200 },
        ),
      )
      .mockResolvedValueOnce(
        new Response(
          JSON.stringify({
            gamesPlayed: 4,
            roundsSolved: 18,
            totalPoints: 14500,
            averageSolveTimeMs: 8200,
          }),
          { status: 200 },
        ),
      )
      .mockResolvedValueOnce(
        new Response(JSON.stringify({ claimedRooms: 2, claimedRoundResults: 7 }), { status: 200 }),
      );

    const updated = await store.updateProfile('  Updated Name  ');
    expect(updated.displayName).toBe('Updated Name');

    const stats = await store.fetchStats();
    expect(stats.totalPoints).toBe(14500);

    const claimed = await store.claimGuest();
    expect(claimed).toEqual({ claimedRooms: 2, claimedRoundResults: 7 });
    const [claimUrl, claimInit] = fetchMock.mock.calls[2] as [string, RequestInit];
    expect(claimUrl).toBe('/api/profile/claim-guest');
    expect(claimInit.method).toBe('POST');
    expect((claimInit.headers as Headers).get('X-Requested-With')).toBe('fetch');
    expect(JSON.parse(String(claimInit.body))).toEqual({ playerSessionId: validSessionId });
  });
});
