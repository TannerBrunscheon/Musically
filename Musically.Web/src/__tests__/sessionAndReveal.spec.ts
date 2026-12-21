import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { MemoryStorage } from '@/__tests__/helpers/memoryStorage';
import {
  buildBottomUpRevealSteps,
  clampRevealIntervalMs,
  computeScoreboardRevealDurationMs,
} from '@/utils/scoreboardReveal';
import {
  buildStageDisplayUrl,
  clearDisplayToken,
  clearHostToken,
  fetchJson,
  getDisplayToken,
  getHostToken,
  getOrCreatePlayerSessionId,
  HttpError,
  isValidUuidV4,
  PLAYER_SESSION_STORAGE_KEY,
  setDisplayToken,
  setHostToken,
} from '@/utils/sessionStorage';

function makePlayers(count: number) {
  return Array.from({ length: count }, (_, idx) => ({
    playerId: `p-${idx + 1}`,
    displayName: `Player_${idx + 1}`,
    totalScore: (count - idx) * 100,
    lastSongPoints: 100,
    isRegistered: false,
  }));
}

describe('sessionStorage & fetchJson helpers', () => {
  let localStore: MemoryStorage;
  let sessionStore: MemoryStorage;

  beforeEach(() => {
    localStore = new MemoryStorage();
    sessionStore = new MemoryStorage();
    vi.stubGlobal('localStorage', localStore);
    vi.stubGlobal('sessionStorage', sessionStore);
  });

  afterEach(() => {
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
  });

  it('creates, validates, and reuses lowercase UUIDv4 playerSessionId in localStorage', () => {
    const mockUuid = '550E8400-E29B-41D4-A716-446655440000';
    const randomUuidSpy = vi
      .spyOn(globalThis.crypto, 'randomUUID')
      .mockReturnValue(mockUuid as `${string}-${string}-${string}-${string}-${string}`);

    const created = getOrCreatePlayerSessionId();
    expect(created).toBe('550e8400-e29b-41d4-a716-446655440000');
    expect(isValidUuidV4(created)).toBe(true);
    expect(localStore.getItem(PLAYER_SESSION_STORAGE_KEY)).toBe(created);
    expect(randomUuidSpy).toHaveBeenCalledTimes(1);

    const reused = getOrCreatePlayerSessionId();
    expect(reused).toBe(created);
    expect(randomUuidSpy).toHaveBeenCalledTimes(1);

    localStore.setItem(PLAYER_SESSION_STORAGE_KEY, 'not-a-uuid');
    const regenerated = getOrCreatePlayerSessionId();
    expect(regenerated).toBe(created);
    expect(randomUuidSpy).toHaveBeenCalledTimes(2);
  });

  it('normalizes roomCode case-insensitively for host tokens in sessionStorage', () => {
    setHostToken(' ab12 ', 'secret-host-token');
    expect(getHostToken('AB12')).toBe('secret-host-token');
    expect(getHostToken('ab12')).toBe('secret-host-token');

    clearHostToken('Ab12');
    expect(getHostToken('AB12')).toBeNull();
  });

  it('stores and clears display tokens and builds Stage Display URLs cleanly', () => {
    setDisplayToken(' ab12 ', 'dt-secret-1');
    expect(getDisplayToken('AB12')).toBe('dt-secret-1');
    expect(buildStageDisplayUrl('https://musically.test/', 'ab12', 'dt-secret-1')).toBe(
      'https://musically.test/stage/AB12?dt=dt-secret-1',
    );
    expect(buildStageDisplayUrl('https://musically.test', 'AB12', '')).toBe('');
    clearDisplayToken('ab12');
    expect(getDisplayToken('AB12')).toBeNull();
  });

  it('attaches credentials and CSRF headers in fetchJson and throws HttpError on failure', async () => {
    const fetchMock = vi.fn().mockResolvedValue(
      new Response(JSON.stringify({ ok: true }), {
        status: 200,
        headers: { 'Content-Type': 'application/json' },
      }),
    );
    vi.stubGlobal('fetch', fetchMock);

    const data = await fetchJson<{ ok: boolean }>('/api/profile/me', {
      method: 'PATCH',
      body: JSON.stringify({ displayName: 'DJ Alice' }),
    });

    expect(data).toEqual({ ok: true });
    expect(fetchMock).toHaveBeenCalledTimes(1);
    const [url, init] = fetchMock.mock.calls[0] as [string, RequestInit];
    expect(url).toBe('/api/profile/me');
    expect(init.credentials).toBe('include');
    const headers = init.headers as Headers;
    expect(headers.get('X-Requested-With')).toBe('fetch');
    expect(headers.get('Content-Type')).toBe('application/json');

    fetchMock.mockResolvedValueOnce(
      new Response(
        JSON.stringify({ error: 'rate_limit_exceeded', message: 'Too many requests.' }),
        { status: 429 },
      ),
    );

    await expect(fetchJson('/api/profile/claim-guest', { method: 'POST' })).rejects.toMatchObject({
      name: 'HttpError',
      status: 429,
      errorCode: 'rate_limit_exceeded',
      message: 'Too many requests.',
    } satisfies Partial<HttpError>);
  });
});

describe('scoreboardReveal helpers', () => {
  it('chunks ranks #4..#N in bottom-up groups of 10 anchored at multiples of 10, followed by #3, #2, #1', () => {
    const steps50 = buildBottomUpRevealSteps(makePlayers(50));
    expect(steps50.map((s) => s.label)).toEqual([
      '#41–#50',
      '#31–#40',
      '#21–#30',
      '#11–#20',
      '#4–#10',
      '#3',
      '#2',
      '#1',
    ]);
    expect(steps50[0]!.entries.map((e) => e.rank)).toEqual([
      41, 42, 43, 44, 45, 46, 47, 48, 49, 50,
    ]);
    expect(steps50[5]!.isTopThreeSolo).toBe(true);

    const steps51 = buildBottomUpRevealSteps(makePlayers(51));
    expect(steps51.map((s) => s.label)).toEqual([
      '#51',
      '#41–#50',
      '#31–#40',
      '#21–#30',
      '#11–#20',
      '#4–#10',
      '#3',
      '#2',
      '#1',
    ]);

    const steps23 = buildBottomUpRevealSteps(makePlayers(23));
    expect(steps23.map((s) => s.label)).toEqual([
      '#21–#23',
      '#11–#20',
      '#4–#10',
      '#3',
      '#2',
      '#1',
    ]);

    const steps7 = buildBottomUpRevealSteps(makePlayers(7));
    expect(steps7.map((s) => s.label)).toEqual(['#4–#7', '#3', '#2', '#1']);

    const steps3 = buildBottomUpRevealSteps(makePlayers(3));
    expect(steps3.map((s) => s.label)).toEqual(['#3', '#2', '#1']);
    expect(buildBottomUpRevealSteps([])).toEqual([]);

    expect(computeScoreboardRevealDurationMs(0)).toBe(0);
    expect(computeScoreboardRevealDurationMs(1)).toBe(0);
    expect(computeScoreboardRevealDurationMs(2)).toBe(1500);
    expect(computeScoreboardRevealDurationMs(50)).toBe(7 * 1500);
    expect(computeScoreboardRevealDurationMs(51)).toBe(8 * 1500);

    expect(clampRevealIntervalMs(0)).toBe(0);
    expect(clampRevealIntervalMs(1000)).toBe(1000);
    expect(clampRevealIntervalMs(1500)).toBe(1500);
    expect(clampRevealIntervalMs(2000)).toBe(2000);
    expect(clampRevealIntervalMs(777)).toBe(1500);
  });
});
