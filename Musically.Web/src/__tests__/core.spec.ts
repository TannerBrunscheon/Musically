import { createPinia, setActivePinia } from 'pinia';
import { effectScope } from 'vue';
import type { RouteLocationNormalizedLoaded } from 'vue-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { HubConnection } from '@microsoft/signalr';
import { HubConnectionState } from '@microsoft/signalr';
import {
  defaultStartSpotifyPlayback,
  Html5AudioPlayer,
  SILENT_WAV_DATA_URI,
  SpotifyPlaybackApiError,
  SpotifyWebPlaybackPlayer,
  isSpotifyDrmSupported,
  type SpotifySdkConstructor,
  type SpotifySdkPlayer,
} from '@/audio/HostAudioPlayer';
import { GameHubClient, gameHubClient } from '@/services/gameHubClient';
import { useHostModeration } from '@/composables/useHostModeration';
import { computeWithinRoundUpcomingOrder, useHostQueue } from '@/composables/useHostQueue';
import { useStageDisplay } from '@/composables/useStageDisplay';
import { normalizeLocalReturnUrl, useAuthStore } from '@/stores/useAuthStore';
import { RoomStatus, RevealTarget, ScoringMode, type RoomQueueDto } from '@/types/game';
import {
  applyRevealsToDualMasks,
  applyRevealsToMask,
  buildHostRevealRow,
  clampGameRounds,
  clampSongsPerRound,
  clampSummaryDurationMs,
  clampTotalRounds,
  DEFAULT_ROUND_DURATION_MS,
  formatDurationMs,
  splitMaskWords,
} from '@/utils/maskUtils';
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

class FakeAudioElement {
  src = '';
  preload = '';
  volume = 1;
  muted = false;
  paused = true;
  currentTime = 0;
  readyState = 1;
  error: { message: string } | null = null;
  volumeHistory: number[] = [];
  playCalls = 0;
  pauseCalls = 0;
  loadCalls = 0;
  private readonly listeners = new Map<string, Set<() => void>>();

  constructor() {
    let internalVolume = 1;
    Object.defineProperty(this, 'volume', {
      get: () => internalVolume,
      set: (value: number) => {
        internalVolume = value;
        this.volumeHistory.push(value);
      },
      configurable: true,
      enumerable: true,
    });
  }

  getAttribute(name: string): string | null {
    return name === 'src' && this.src ? this.src : null;
  }

  removeAttribute(name: string): void {
    if (name === 'src') {
      this.src = '';
    }
  }

  addEventListener(event: string, listener: () => void): void {
    let set = this.listeners.get(event);
    if (!set) {
      set = new Set();
      this.listeners.set(event, set);
    }
    set.add(listener);
  }

  removeEventListener(event: string, listener: () => void): void {
    this.listeners.get(event)?.delete(listener);
  }

  emit(event: string): void {
    for (const listener of Array.from(this.listeners.get(event) ?? [])) {
      listener();
    }
  }

  load(): void {
    this.loadCalls += 1;
  }

  async play(): Promise<void> {
    this.playCalls += 1;
    this.paused = false;
  }

  pause(): void {
    this.pauseCalls += 1;
    this.paused = true;
  }
}

describe('maskUtils', () => {
  it('applies character reveals cleanly and ignores out-of-bounds indices', () => {
    const initial = '____ __ _____';
    const updated = applyRevealsToMask(initial, [
      { index: 0, char: 'B' },
      { index: 5, char: 'i' },
      { index: -1, char: 'X' },
      { index: 99, char: 'Z' },
    ]);

    expect(updated).toBe('B___ i_ _____');
  });

  it('splits masked titles into mobile-friendly word tokens', () => {
    expect(splitMaskWords('')).toEqual([]);
    expect(splitMaskWords('   ')).toEqual([]);
    expect(splitMaskWords('____ & __.')).toEqual(['____', '&', '__.']);
    expect(splitMaskWords('  ____   ____  ')).toEqual(['____', '____']);
  });

  it('clamps totalRounds and summaryDurationMs to contract bounds', () => {
    expect(clampTotalRounds(1)).toBe(5);
    expect(clampTotalRounds(5)).toBe(5);
    expect(clampTotalRounds(12.4)).toBe(12);
    expect(clampTotalRounds(50)).toBe(20);
    expect(clampTotalRounds(Number.NaN)).toBe(10);

    expect(clampSummaryDurationMs(500)).toBe(3000);
    expect(clampSummaryDurationMs(3000)).toBe(3000);
    expect(clampSummaryDurationMs(15000)).toBe(15000);
    expect(clampSummaryDurationMs(90000)).toBe(30000);
    expect(clampSummaryDurationMs(Number.POSITIVE_INFINITY)).toBe(10000);
  });

  it('formats durations in m:ss format', () => {
    expect(formatDurationMs(-500)).toBe('0:00');
    expect(formatDurationMs(0)).toBe('0:00');
    expect(formatDurationMs(5000)).toBe('0:05');
    expect(formatDurationMs(30000)).toBe('0:30');
    expect(formatDurationMs(65400)).toBe('1:05');
    expect(formatDurationMs(Number.NaN)).toBe('0:00');
  });

  it('builds aligned host reveal words with revealed letters, ghosted hidden letters, and punctuation', () => {
    const row = buildHostRevealRow('___rl_g__ B_ul_v__d', 'Starlight Boulevard');
    expect(row.words).toHaveLength(2);
    expect(row.totalLetters).toBe(18);
    expect(row.revealedLetters).toBe(8);
    expect(row.words[0]?.[0]).toEqual({ char: 'S', state: 'hidden' });
    expect(row.words[0]?.[3]).toEqual({ char: 'r', state: 'revealed' });
    expect(row.words[1]?.[0]).toEqual({ char: 'B', state: 'revealed' });
    expect(row.words[1]?.[1]).toEqual({ char: 'o', state: 'hidden' });

    const punctRow = buildHostRevealRow("_'m _k!", "I'm Ok!");
    expect(punctRow.totalLetters).toBe(4);
    expect(punctRow.revealedLetters).toBe(2);
    expect(punctRow.words[0]?.[1]).toEqual({ char: "'", state: 'punct' });
    expect(punctRow.words[1]?.[2]).toEqual({ char: '!', state: 'punct' });

    // Falls back gracefully when answer is absent or mismatched length
    const fallbackRow = buildHostRevealRow('_ch_ V_l__y', null);
    expect(fallbackRow.words).toHaveLength(2);
    expect(fallbackRow.words[0]?.[0]).toEqual({ char: '', state: 'hidden' });
    expect(fallbackRow.words[0]?.[1]).toEqual({ char: 'c', state: 'revealed' });
  });

  it('computes within-round upcoming track order while ignoring locked slots and completed rounds', async () => {
    const sampleQueue: RoomQueueDto = {
      roomCode: 'QUE1',
      currentGameRoundNumber: 1,
      currentSongNumber: 1,
      rounds: [
        {
          gameRoundNumber: 1,
          providerType: 'local',
          externalPlaylistId: null,
          playlistName: 'Built-in Demo Pack',
          configuredSongsCount: 3,
          effectiveSongsCount: 3,
          isCappedToPlaylist: false,
          isStarted: true,
          isCompleted: false,
          remainingPoolTracksCount: 3,
          songs: [
            { songNumber: 1, trackId: 't1', cleanTitle: 'One', artistName: 'A1', albumArtUrl: null, status: 'playing' },
            { songNumber: 2, trackId: 't2', cleanTitle: 'Two', artistName: 'A2', albumArtUrl: null, status: 'upcoming' },
            { songNumber: 3, trackId: 't3', cleanTitle: 'Three', artistName: 'A3', albumArtUrl: null, status: 'upcoming' },
          ],
        },
        {
          gameRoundNumber: 2,
          providerType: 'local',
          externalPlaylistId: null,
          playlistName: 'Built-in Demo Pack',
          configuredSongsCount: 1,
          effectiveSongsCount: 1,
          isCappedToPlaylist: false,
          isStarted: true,
          isCompleted: true,
          remainingPoolTracksCount: 0,
          songs: [
            { songNumber: 1, trackId: 't4', cleanTitle: 'Four', artistName: 'A4', albumArtUrl: null, status: 'played' },
          ],
        },
      ],
    };

    // Moving locked song #1 returns null
    expect(computeWithinRoundUpcomingOrder(sampleQueue, 1, 1, 2)).toBeNull();
    // Moving upcoming song #2 -> #3 swaps upcoming slice cleanly
    expect(computeWithinRoundUpcomingOrder(sampleQueue, 1, 2, 3)).toEqual(['t3', 't2']);
    // Completed round returns null
    expect(computeWithinRoundUpcomingOrder(sampleQueue, 2, 1, 1)).toBeNull();

    const { ref } = await import('vue');
    const roomCode = ref<string | null>('QUE1');
    const queueComposable = useHostQueue({ roomCode, requireHostToken: () => 'host-tok' });
    queueComposable.applyQueueUpdate(sampleQueue);
    expect(queueComposable.upcomingSongCount.value).toBe(2);
    queueComposable.resetQueue();
    expect(queueComposable.queue.value).toBeNull();
    expect(queueComposable.upcomingSongCount.value).toBe(0);
  });

  it('loads moderation roster, adjusts score, and kicks players strictly by public playerId in useHostModeration', async () => {
    const { ref } = await import('vue');
    const { gameHubClient } = await import('@/services/gameHubClient');

    const getRosterSpy = vi.spyOn(gameHubClient, 'getModerationRoster').mockResolvedValue({
      roomCode: 'MOD1',
      currentGameRoundNumber: 2,
      scoringMode: ScoringMode.Relative,
      totalCount: 1,
      page: 1,
      pageSize: 20,
      totalPages: 1,
      players: [
        {
          playerId: 'pub-1',
          displayName: 'AliceMod',
          isRegistered: true,
          isConnected: true,
          currentSongScore: 300,
          currentRoundScore: 800,
          totalScore: 1000,
          hasSolvedTitle: true,
          hasSolvedArtist: false,
          roundScores: { '1': 900, '2': 800 },
        },
      ],
    });
    const adjustSpy = vi.spyOn(gameHubClient, 'adjustPlayerScore').mockResolvedValue({
      playerId: 'pub-1',
      displayName: 'AliceMod',
      isRegistered: true,
      isConnected: true,
      currentSongScore: 300,
      currentRoundScore: 950,
      totalScore: 1000,
      hasSolvedTitle: true,
      hasSolvedArtist: false,
      roundScores: { '1': 900, '2': 950 },
    });
    const kickSpy = vi.spyOn(gameHubClient, 'kickPlayer').mockResolvedValue();

    const roomCode = ref<string | null>('MOD1');
    const mod = useHostModeration({ roomCode, requireHostToken: () => 'host-tok' });

    await mod.loadModerationRoster(1, 'alice');
    expect(getRosterSpy).toHaveBeenCalledWith('MOD1', 'host-tok', 'alice', 1, 20);
    expect(mod.moderationRoster.value?.players[0]?.playerId).toBe('pub-1');

    const adjusted = await mod.adjustPlayerScore('pub-1', 2, 150, 'Bonus');
    expect(adjusted).toBe(true);
    expect(adjustSpy).toHaveBeenCalledWith('MOD1', 'host-tok', 'pub-1', 2, 150, 'Bonus');

    const kicked = await mod.kickPlayer('pub-1', null);
    expect(kicked).toBe(true);
    expect(kickSpy).toHaveBeenCalledWith('MOD1', 'host-tok', 'pub-1', null);

    mod.resetModeration();
    expect(mod.moderationRoster.value).toBeNull();
  });
});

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

describe('GameHubClient', () => {
  it('invokes hub methods, fires reconnected callbacks, and preserves listeners across restartConnection', async () => {
    let reconnectedHandler: ((connectionId?: string) => void) | undefined;
    const handlers = new Map<string, (...args: unknown[]) => void>();
    const invokeSpy = vi.fn(async () => ({ roomCode: 'ABCD', hostToken: 'tok-1' }));
    const startSpy = vi.fn(async () => {
      mockConn.state = HubConnectionState.Connected;
    });
    const stopSpy = vi.fn(async () => {
      mockConn.state = HubConnectionState.Disconnected;
    });

    const mockConn = {
      state: HubConnectionState.Disconnected,
      connectionId: 'conn-1',
      start: startSpy,
      stop: stopSpy,
      invoke: invokeSpy,
      on: vi.fn((name: string, fn: (...args: unknown[]) => void) => {
        handlers.set(name, fn);
      }),
      off: vi.fn((name: string) => {
        handlers.delete(name);
      }),
      onreconnected: vi.fn((cb: (connectionId?: string) => void) => {
        reconnectedHandler = cb;
      }),
      onreconnecting: vi.fn(),
      onclose: vi.fn(),
    };

    const client = new GameHubClient(() => mockConn as unknown as HubConnection);
    const snapshotSpy = vi.fn();
    const reconnectedSpy = vi.fn();

    client.on('FullStateSync', snapshotSpy);
    client.onReconnected(reconnectedSpy);

    const created = await client.createRoom('DJ Host', 10, 'local', null);
    expect(created).toEqual({ roomCode: 'ABCD', hostToken: 'tok-1' });
    expect(invokeSpy).toHaveBeenCalledWith('CreateRoom', 'DJ Host', 10, 'local', null);

    reconnectedHandler?.('conn-2');
    expect(reconnectedSpy).toHaveBeenCalledWith('conn-2');

    await client.restartConnection();
    expect(stopSpy).toHaveBeenCalledTimes(1);
    expect(startSpy).toHaveBeenCalledTimes(2);

    handlers.get('FullStateSync')?.({
      roomCode: 'ABCD',
      status: RoomStatus.Playing,
      roundNumber: 1,
      totalRounds: 10,
      currentRoundId: 'round-1',
      currentTitleMask: '____',
      currentArtistMask: '______',
      currentMask: '____',
      elapsedMs: 1000,
      durationMs: DEFAULT_ROUND_DURATION_MS,
      hasSolvedTitle: false,
      hasSolvedArtist: false,
      hasSolvedCurrentRound: false,
      callerTotalScore: 0,
      hostPlaybackProvider: null,
      hostPlaybackUri: null,
      hostStartOffsetMs: null,
      hostLastKnownAudioOffsetMs: null,
      topPlayers: [],
    });

    const dual = applyRevealsToDualMasks('____', '___', [
      { index: 0, char: 'S', target: RevealTarget.Title },
      { index: 1, char: 'o', target: RevealTarget.Artist },
      { index: 2, char: 'T', target: 'Artist' },
    ]);
    expect(dual).toEqual({ titleMask: 'S___', artistMask: '_oT' });
    expect(DEFAULT_ROUND_DURATION_MS).toBe(60000);

    expect(snapshotSpy).toHaveBeenCalledTimes(1);
  });
});

describe('HostAudioPlayer', () => {
  afterEach(() => {
    vi.useRealTimers();
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
  });

  it('Html5AudioPlayer unlocks, seeks to startOffsetMs, normalizes elapsed ms, and fades out smoothly', async () => {
    vi.useFakeTimers();
    const fakeAudio = new FakeAudioElement();
    const player = new Html5AudioPlayer(() => fakeAudio as unknown as HTMLAudioElement);

    await player.unlockFromGesture();
    expect(fakeAudio.playCalls).toBe(1);
    expect(fakeAudio.pauseCalls).toBe(1);
    expect(fakeAudio.muted).toBe(false);

    const onPlaying = vi.fn();
    await player.loadAndPlay('/media/track-1', 15000, { onPlaying });
    expect(fakeAudio.src).toBe('/media/track-1');
    expect(fakeAudio.currentTime).toBe(15);

    fakeAudio.emit('playing');
    fakeAudio.emit('playing');
    expect(onPlaying).toHaveBeenCalledTimes(1);

    fakeAudio.currentTime = 22.5;
    expect(player.getCurrentElapsedMs()).toBe(7500);

    fakeAudio.currentTime = 10;
    expect(player.getCurrentElapsedMs()).toBe(0);

    const fadePromise = player.fadeOutToStop(400);
    await vi.advanceTimersByTimeAsync(200);
    expect(fakeAudio.volume).toBeGreaterThan(0);
    expect(fakeAudio.volume).toBeLessThan(1);

    await vi.advanceTimersByTimeAsync(250);
    await fadePromise;
    expect(fakeAudio.paused).toBe(true);
    expect(fakeAudio.volume).toBe(1);
    expect(fakeAudio.volumeHistory.some((v) => v > 0 && v < 1)).toBe(true);
    expect(fakeAudio.volumeHistory).toContain(0);

    const onResumePlaying = vi.fn();
    await player.seekAndResume('/media/track-1', 6000, { onPlaying: onResumePlaying }, 15000);
    expect(fakeAudio.currentTime).toBe(21);
    fakeAudio.emit('playing');
    expect(onResumePlaying).toHaveBeenCalledTimes(1);
    expect(player.getCurrentElapsedMs()).toBe(6000);

    player.dispose();
  });

  it('Html5AudioPlayer uses a non-empty PCM WAV data URI and propagates NotAllowedError on unlock', async () => {
    const [, b64] = SILENT_WAV_DATA_URI.split(',');
    const bytes = Uint8Array.from(atob(b64), (ch) => ch.charCodeAt(0));
    expect(bytes.byteLength).toBeGreaterThan(44);
    const dataSize =
      bytes[40] | (bytes[41] << 8) | (bytes[42] << 16) | (bytes[43] << 24);
    expect(dataSize).toBeGreaterThan(0);

    const blockedAudio = new FakeAudioElement();
    blockedAudio.play = () => Promise.reject(Object.assign(new Error('Blocked'), { name: 'NotAllowedError' }));
    const blockedPlayer = new Html5AudioPlayer(() => blockedAudio as unknown as HTMLAudioElement);
    await expect(blockedPlayer.unlockFromGesture()).rejects.toThrow('Blocked');
  });

  it('SpotifyWebPlaybackPlayer checks DRM and normalizes round-relative elapsed time', async () => {
    vi.stubGlobal('navigator', {
      requestMediaKeySystemAccess: vi.fn().mockResolvedValue({}),
    });
    expect(await isSpotifyDrmSupported()).toBe(true);

    vi.stubGlobal('navigator', {
      requestMediaKeySystemAccess: vi.fn().mockRejectedValue(new Error('Unsupported')),
    });
    expect(await isSpotifyDrmSupported()).toBe(false);

    const stateCallbacks: Array<(state: { paused: boolean; position: number; track_window?: { current_track?: { uri?: string } } } | null) => void> = [];
    const fakeSdkPlayer: SpotifySdkPlayer = {
      connect: vi.fn().mockResolvedValue(true),
      disconnect: vi.fn(),
      pause: vi.fn().mockResolvedValue(undefined),
      resume: vi.fn().mockResolvedValue(undefined),
      seek: vi.fn().mockResolvedValue(undefined),
      setVolume: vi.fn().mockResolvedValue(undefined),
      addListener: vi.fn((event: string, cb: (...args: unknown[]) => void) => {
        if (event === 'ready') {
          cb({ device_id: 'dev-123' });
        } else if (event === 'player_state_changed') {
          stateCallbacks.push(cb as (state: unknown) => void);
        }
      }),
    };

    const FakeConstructor = vi.fn(function FakeSpotifyPlayer() {
      return fakeSdkPlayer;
    }) as unknown as SpotifySdkConstructor;

    const spotifyPlayer = new SpotifyWebPlaybackPlayer({
      fetchToken: async () => 'spotify-token',
      getSdkConstructor: async () => FakeConstructor,
      startRemotePlayback: vi.fn().mockResolvedValue(undefined),
    });

    const onPlaying = vi.fn();
    await spotifyPlayer.loadAndPlay('spotify:track:abc', 30000, { onPlaying });

    // Paused or pre-offset updates must not confirm playback start.
    stateCallbacks[0]?.({
      paused: true,
      position: 30500,
      track_window: { current_track: { uri: 'spotify:track:abc' } },
    });
    stateCallbacks[0]?.({
      paused: false,
      position: 30000,
      track_window: { current_track: { uri: 'spotify:track:abc' } },
    });
    expect(onPlaying).not.toHaveBeenCalled();

    // Non-paused state advancing past startOffsetMs triggers onPlaying once and normalizes elapsed ms.
    stateCallbacks[0]?.({
      paused: false,
      position: 34250,
      track_window: { current_track: { uri: 'spotify:track:abc' } },
    });
    expect(onPlaying).toHaveBeenCalledTimes(1);
    expect(spotifyPlayer.getCurrentElapsedMs()).toBeGreaterThanOrEqual(4250);

    spotifyPlayer.dispose();
  });

  it('defaultStartSpotifyPlayback transfers device and retries when Spotify returns 404 Device not found', async () => {
    const calls: Array<{ url: string; method: string }> = [];
    const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = typeof input === 'string' ? input : input.toString();
      const method = init?.method ?? 'GET';
      calls.push({ url, method });

      if (url.includes('/me/player/play')) {
        const playAttempt = calls.filter((c) => c.url.includes('/me/player/play')).length;
        if (playAttempt === 1) {
          return new Response(
            JSON.stringify({ error: { status: 404, message: 'Device not found' } }),
            { status: 404 },
          );
        }
        return new Response(null, { status: 204 });
      }

      if (url === 'https://api.spotify.com/v1/me/player') {
        expect(JSON.parse(String(init?.body))).toEqual({
          device_ids: ['dev-lag-1'],
          play: false,
        });
        return new Response(null, { status: 204 });
      }

      return new Response(null, { status: 500 });
    });
    vi.stubGlobal('fetch', fetchMock);

    await defaultStartSpotifyPlayback(
      'dev-lag-1',
      'tok-1',
      'spotify:track:lag',
      0,
      async () => undefined,
      [1, 1],
    );

    expect(calls).toEqual([
      { url: 'https://api.spotify.com/v1/me/player/play?device_id=dev-lag-1', method: 'PUT' },
      { url: 'https://api.spotify.com/v1/me/player', method: 'PUT' },
      { url: 'https://api.spotify.com/v1/me/player/play?device_id=dev-lag-1', method: 'PUT' },
    ]);
  });

  it('SpotifyWebPlaybackPlayer reconnects stale device_id on 404 and forces fresh device on resume unlock', async () => {
    vi.stubGlobal('navigator', {
      requestMediaKeySystemAccess: vi.fn().mockResolvedValue({}),
    });

    const issuedDevices = ['dev-stale-1', 'dev-stale-2', 'dev-fresh-3'];
    const createdPlayers: Array<{
      deviceId: string;
      disconnect: ReturnType<typeof vi.fn>;
      activateElement: ReturnType<typeof vi.fn>;
    }> = [];

    const FakeConstructor = vi.fn(function FakeSpotifyPlayer() {
      const assignedDevice = issuedDevices.shift() ?? 'dev-extra';
      const disconnect = vi.fn();
      const activateElement = vi.fn().mockResolvedValue(undefined);
      createdPlayers.push({ deviceId: assignedDevice, disconnect, activateElement });

      const sdkPlayer: SpotifySdkPlayer = {
        connect: vi.fn().mockResolvedValue(true),
        disconnect,
        activateElement,
        pause: vi.fn().mockResolvedValue(undefined),
        resume: vi.fn().mockResolvedValue(undefined),
        seek: vi.fn().mockResolvedValue(undefined),
        setVolume: vi.fn().mockResolvedValue(undefined),
        addListener: vi.fn((event: string, cb: (...args: unknown[]) => void) => {
          if (event === 'ready') {
            cb({ device_id: assignedDevice });
          }
        }),
      };
      return sdkPlayer;
    }) as unknown as SpotifySdkConstructor;

    const startRemotePlayback = vi.fn(async (deviceId: string) => {
      if (deviceId !== 'dev-fresh-3') {
        throw new SpotifyPlaybackApiError(
          404,
          'Spotify playback transfer failed with status 404: Device not found',
        );
      }
    });

    const spotifyPlayer = new SpotifyWebPlaybackPlayer({
      fetchToken: async () => 'spotify-token',
      getSdkConstructor: async () => FakeConstructor,
      startRemotePlayback,
    });

    // Initial unlock creates dev-stale-1 and activates its audio element.
    await spotifyPlayer.unlockFromGesture();
    expect(createdPlayers).toHaveLength(1);
    expect(createdPlayers[0]!.activateElement).toHaveBeenCalledTimes(1);

    // LoadTrack fails with 404 on dev-stale-1, automatically reconnects to dev-stale-2, still 404 -> throws.
    await expect(
      spotifyPlayer.loadAndPlay('spotify:track:abc', 0, { onPlaying: vi.fn() }),
    ).rejects.toThrow('Device not found');
    expect(createdPlayers[0]!.disconnect).toHaveBeenCalledTimes(1);
    expect(createdPlayers).toHaveLength(2);
    expect(startRemotePlayback).toHaveBeenNthCalledWith(1, 'dev-stale-1', 'spotify-token', 'spotify:track:abc', 0);
    expect(startRemotePlayback).toHaveBeenNthCalledWith(2, 'dev-stale-2', 'spotify-token', 'spotify:track:abc', 0);

    // Clicking Resume triggers unlockFromGesture(), which now forces a fresh SDK reconnect (dev-fresh-3)
    // instead of reusing dev-stale-2, and loadAndPlay succeeds cleanly.
    await spotifyPlayer.unlockFromGesture();
    expect(createdPlayers[1]!.disconnect).toHaveBeenCalledTimes(1);
    expect(createdPlayers).toHaveLength(3);
    expect(createdPlayers[2]!.activateElement).toHaveBeenCalledTimes(1);

    await spotifyPlayer.loadAndPlay('spotify:track:abc', 0, { onPlaying: vi.fn() });
    expect(startRemotePlayback).toHaveBeenNthCalledWith(3, 'dev-fresh-3', 'spotify-token', 'spotify:track:abc', 0);

    spotifyPlayer.dispose();
  });
});

describe('scoreboardReveal & hierarchy helpers', () => {
  function makePlayers(count: number) {
    return Array.from({ length: count }, (_, idx) => ({
      playerId: `p-${idx + 1}`,
      displayName: `Player_${idx + 1}`,
      totalScore: (count - idx) * 100,
      lastRoundPoints: 100,
      isRegistered: false,
    }));
  }

  it('chunks ranks #6..#N in remainder-first bottom-up groups of 5 followed by #5..#1 individually', () => {
    const steps23 = buildBottomUpRevealSteps(makePlayers(23));
    expect(steps23.map((s) => s.label)).toEqual([
      '#21–#23',
      '#16–#20',
      '#11–#15',
      '#6–#10',
      '#5',
      '#4',
      '#3',
      '#2',
      '#1',
    ]);
    expect(steps23[0]!.entries.map((e) => e.rank)).toEqual([21, 22, 23]);
    expect(steps23[4]!.isTopFiveSolo).toBe(true);

    const steps7 = buildBottomUpRevealSteps(makePlayers(7));
    expect(steps7.map((s) => s.label)).toEqual(['#6–#7', '#5', '#4', '#3', '#2', '#1']);

    const steps3 = buildBottomUpRevealSteps(makePlayers(3));
    expect(steps3.map((s) => s.label)).toEqual(['#3', '#2', '#1']);
    expect(buildBottomUpRevealSteps([])).toEqual([]);

    expect(computeScoreboardRevealDurationMs(0)).toBe(0);
    expect(computeScoreboardRevealDurationMs(1)).toBe(0);
    expect(computeScoreboardRevealDurationMs(2)).toBe(1500);
    expect(computeScoreboardRevealDurationMs(23)).toBe(8 * 1500);

    expect(clampRevealIntervalMs(0)).toBe(0);
    expect(clampRevealIntervalMs(1000)).toBe(1000);
    expect(clampRevealIntervalMs(1500)).toBe(1500);
    expect(clampRevealIntervalMs(2000)).toBe(2000);
    expect(clampRevealIntervalMs(777)).toBe(1500);
  });

  it('clamps configurable game rounds and songs per round to contract bounds', () => {
    expect(clampGameRounds(0)).toBe(1);
    expect(clampGameRounds(3)).toBe(3);
    expect(clampGameRounds(99)).toBe(20);
    expect(clampSongsPerRound(0)).toBe(1);
    expect(clampSongsPerRound(5)).toBe(5);
    expect(clampSongsPerRound(200)).toBe(50);
  });

  it('invokes createGameRoom, startNextSong, completeScoreboardReveal, getRoomScoreboards and delivers SongContextUpdated / StageSummaryUpdated', async () => {
    const invoked: Array<{ method: string; args: unknown[] }> = [];
    const handlers = new Map<string, (...args: unknown[]) => void>();
    const fakeConn = {
      state: HubConnectionState.Connected,
      connectionId: 'conn-hier',
      start: vi.fn(async () => {}),
      stop: vi.fn(async () => {}),
      on: vi.fn((event: string, fn: (...args: unknown[]) => void) => {
        handlers.set(event, fn);
      }),
      off: vi.fn((event: string) => {
        handlers.delete(event);
      }),
      onreconnected: vi.fn(),
      onreconnecting: vi.fn(),
      onclose: vi.fn(),
      invoke: vi.fn(async (method: string, ...args: unknown[]) => {
        invoked.push({ method, args });
        if (method === 'GetRoomScoreboards') {
          return { roomCode: 'ABCD', primaryLeaderboard: [], secondaryLeaderboard: [] };
        }
        return { roomCode: 'ABCD', hostToken: 'tok' };
      }),
    } as unknown as HubConnection;

    const client = new GameHubClient(() => fakeConn);
    const contextSpy = vi.fn();
    const summarySpy = vi.fn();
    const revealCompleteSpy = vi.fn();
    const optionsUpdatedSpy = vi.fn();
    client.setHandlers({
      SongContextUpdated: contextSpy,
      StageSummaryUpdated: summarySpy,
      ScoreboardRevealCompleted: revealCompleteSpy,
      RoomOptionsUpdated: optionsUpdatedSpy,
    });

    await client.createGameRoom('Host', 3, 5, 'local', null, null, 0);
    await client.startNextSong('ABCD', 'tok');
    await client.completeScoreboardReveal('ABCD', 'tok');
    await client.notifyStageRevealCompleted('ABCD', 'dt-1');
    await client.updateRoomOptions('ABCD', 'tok', { endSongEarlyEnabled: false, scoreboardRevealIntervalMs: 1000 });
    await client.getRoomScoreboards('ABCD');

    expect(invoked.map((x) => x.method)).toEqual([
      'CreateGameRoom',
      'StartNextSong',
      'CompleteScoreboardReveal',
      'NotifyStageRevealCompleted',
      'UpdateRoomOptions',
      'GetRoomScoreboards',
    ]);

    handlers.get('SongContextUpdated')?.({
      roundId: 'r-1',
      gameRoundNumber: 1,
      totalGameRounds: 3,
      songNumber: 2,
      effectiveSongsInRound: 5,
      roundPlaylistName: 'Demo Pack',
      scoringMode: 0,
    });
    expect(contextSpy).toHaveBeenCalledWith(expect.objectContaining({ gameRoundNumber: 1, songNumber: 2 }));

    handlers.get('StageSummaryUpdated')?.({
      roundId: 'r-1',
      summaryKind: 0,
      status: 6,
    });
    expect(summarySpy).toHaveBeenCalledWith(expect.objectContaining({ summaryKind: 0, status: 6 }));

    handlers.get('ScoreboardRevealCompleted')?.();
    expect(revealCompleteSpy).toHaveBeenCalledTimes(1);

    handlers.get('RoomOptionsUpdated')?.({
      scoringMode: ScoringMode.Relative,
      endSongEarlyEnabled: false,
      autoAdvanceEnabled: true,
      summaryDurationMs: 6000,
      scoreboardRevealIntervalMs: 0,
    });
    expect(optionsUpdatedSpy).toHaveBeenCalledWith(
      expect.objectContaining({
        scoringMode: ScoringMode.Relative,
        endSongEarlyEnabled: false,
        scoreboardRevealIntervalMs: 0,
      }),
    );
  });

  it('stores/clears display tokens, builds Stage Display URLs, routes setSinkId, and wires Slice 1 Hub calls', async () => {
    const sessionStore = new MemoryStorage();
    vi.stubGlobal('sessionStorage', sessionStore);

    setDisplayToken(' ab12 ', 'dt-secret-1');
    expect(getDisplayToken('AB12')).toBe('dt-secret-1');
    expect(buildStageDisplayUrl('https://musically.test/', 'ab12', 'dt-secret-1')).toBe(
      'https://musically.test/stage/AB12?dt=dt-secret-1',
    );
    expect(buildStageDisplayUrl('https://musically.test', 'AB12', '')).toBe('');
    clearDisplayToken('ab12');
    expect(getDisplayToken('AB12')).toBeNull();

    // Verify Html5AudioPlayer.setSinkId forwards to HTMLAudioElement.setSinkId
    const setSinkIdSpy = vi.fn(async () => {});
    const listeners = new Map<string, Set<() => void>>();
    const fakeAudio = {
      src: '',
      muted: false,
      paused: true,
      volume: 1,
      currentTime: 0,
      readyState: 1,
      preload: 'auto',
      getAttribute: () => fakeAudio.src,
      removeAttribute: () => {
        fakeAudio.src = '';
      },
      load: vi.fn(),
      pause: vi.fn(() => {
        fakeAudio.paused = true;
      }),
      play: vi.fn(async () => {
        fakeAudio.paused = false;
      }),
      setSinkId: setSinkIdSpy,
      addEventListener: vi.fn((evt: string, cb: () => void) => {
        let set = listeners.get(evt);
        if (!set) {
          set = new Set();
          listeners.set(evt, set);
        }
        set.add(cb);
      }),
      removeEventListener: vi.fn(),
    } as unknown as HTMLAudioElement;

    const player = new Html5AudioPlayer(() => fakeAudio);
    await player.setSinkId('speaker-hdmi-1');
    await player.unlockFromGesture();
    expect(setSinkIdSpy).toHaveBeenCalledWith('speaker-hdmi-1');
    await player.setSinkId('speaker-usb-2');
    expect(setSinkIdSpy).toHaveBeenCalledWith('speaker-usb-2');
    player.dispose();

    // Verify Slice 1 GameHubClient methods and events
    const handlers = new Map<string, (...args: unknown[]) => void>();
    const invoked: Array<{ method: string; args: unknown[] }> = [];
    const fakeConn = {
      state: HubConnectionState.Connected,
      connectionId: 'conn-slice1',
      start: vi.fn(async () => {}),
      stop: vi.fn(async () => {}),
      on: vi.fn((name: string, fn: (...args: unknown[]) => void) => {
        handlers.set(name, fn);
      }),
      off: vi.fn(),
      onreconnected: vi.fn(),
      onreconnecting: vi.fn(),
      onclose: vi.fn(),
      invoke: vi.fn(async (method: string, ...args: unknown[]) => {
        invoked.push({ method, args });
        if (method === 'GetDisplayToken' || method === 'RegenerateDisplayToken') {
          return { roomCode: 'ABCD', displayToken: 'dt-new' };
        }
        if (method === 'GetDisplayPlayersPage') {
          return { roomCode: 'ABCD', totalCount: 1, page: 1, pageSize: 12, totalPages: 1, players: [] };
        }
        return undefined;
      }),
    } as unknown as HubConnection;

    const client = new GameHubClient(() => fakeConn);
    const metaSpy = vi.fn();
    const revokedSpy = vi.fn();
    client.setHandlers({
      HostSongMetadataUpdated: metaSpy,
      DisplayTokenRevoked: revokedSpy,
    });

    await client.getDisplayToken('ABCD', 'ht');
    await client.regenerateDisplayToken('ABCD', 'ht');
    await client.joinRoomAsDisplay('ABCD', 'dt-new');
    await client.getDisplayPlayersPage('ABCD', 'dt-new', 2, 12);
    await client.pausePlayback('ABCD', 'ht', 'r-1');
    await client.skipCurrentSong('ABCD', 'ht', 'r-1');

    expect(invoked.map((x) => x.method)).toEqual([
      'GetDisplayToken',
      'RegenerateDisplayToken',
      'JoinRoomAsDisplay',
      'GetDisplayPlayersPage',
      'PausePlayback',
      'SkipCurrentSong',
    ]);

    handlers.get('HostSongMetadataUpdated')?.({ roundId: 'r-1', cleanTitle: 'Midnight Skyline' });
    expect(metaSpy).toHaveBeenCalledWith(expect.objectContaining({ cleanTitle: 'Midnight Skyline' }));
    handlers.get('DisplayTokenRevoked')?.('ABCD');
    expect(revokedSpy).toHaveBeenCalledWith('ABCD');
  });

  it('useStageDisplay syncs scoreboardRevealIntervalMs from RoomSyncSnapshotDto and live RoomOptionsUpdated broadcasts', () => {
    let registeredHandlers: Parameters<typeof gameHubClient.setHandlers>[0] | null = null;
    const setHandlersSpy = vi.spyOn(gameHubClient, 'setHandlers').mockImplementation((handlers) => {
      registeredHandlers = handlers;
      return () => {};
    });

    const scope = effectScope();
    try {
      const stage = scope.run(() =>
        useStageDisplay({
          params: { roomCode: 'STG1' },
          query: { dt: 'tok1' },
        } as unknown as RouteLocationNormalizedLoaded),
      )!;

      stage.registerHubListeners();
      expect(stage.scoreboardRevealIntervalMs.value).toBe(1500);

      registeredHandlers?.FullStateSync?.({
        roomCode: 'STG1',
        status: RoomStatus.Playing,
        scoringMode: ScoringMode.Absolute,
        roundNumber: 1,
        totalRounds: 2,
        songsPerRound: 5,
        songNumber: 1,
        effectiveSongsInRound: 5,
        gameRoundNumber: 1,
        currentTitleMask: '____',
        currentArtistMask: '____',
        elapsedMs: 1000,
        durationMs: 60000,
        revealedChars: [],
        topPlayers: [],
        roomOptions: {
          scoringMode: ScoringMode.Absolute,
          endSongEarlyEnabled: true,
          autoAdvanceEnabled: true,
          summaryDurationMs: 10000,
          scoreboardRevealIntervalMs: 0,
        },
      });
      expect(stage.scoreboardRevealIntervalMs.value).toBe(0);

      registeredHandlers?.RoomOptionsUpdated?.({
        scoringMode: ScoringMode.Absolute,
        endSongEarlyEnabled: false,
        autoAdvanceEnabled: true,
        summaryDurationMs: 12000,
        scoreboardRevealIntervalMs: 2000,
      });
      expect(stage.scoreboardRevealIntervalMs.value).toBe(2000);

      // Invalid reveal speeds clamp safely back to default 1500ms
      registeredHandlers?.RoomOptionsUpdated?.({
        scoringMode: ScoringMode.Absolute,
        endSongEarlyEnabled: false,
        autoAdvanceEnabled: true,
        summaryDurationMs: 12000,
        scoreboardRevealIntervalMs: 9999,
      });
      expect(stage.scoreboardRevealIntervalMs.value).toBe(1500);
    } finally {
      scope.stop();
      setHandlersSpy.mockRestore();
    }
  });
});
