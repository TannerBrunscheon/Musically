import { afterEach, describe, expect, it, vi } from 'vitest';
import { FakeAudioElement } from '@/__tests__/helpers/fakeAudioElement';
import {
  defaultStartSpotifyPlayback,
  Html5AudioPlayer,
  isSpotifyDrmSupported,
  SILENT_WAV_DATA_URI,
  SpotifyPlaybackApiError,
  type SpotifySdkConstructor,
  type SpotifySdkPlayer,
  SpotifyWebPlaybackPlayer,
} from '@/audio/HostAudioPlayer';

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
    const dataSize = bytes[40] | (bytes[41] << 8) | (bytes[42] << 16) | (bytes[43] << 24);
    expect(dataSize).toBeGreaterThan(0);

    const blockedAudio = new FakeAudioElement();
    blockedAudio.play = () =>
      Promise.reject(Object.assign(new Error('Blocked'), { name: 'NotAllowedError' }));
    const blockedPlayer = new Html5AudioPlayer(() => blockedAudio as unknown as HTMLAudioElement);
    await expect(blockedPlayer.unlockFromGesture()).rejects.toThrow('Blocked');
  });

  it('Html5AudioPlayer routes preferred speaker output via setSinkId', async () => {
    const setSinkIdSpy = vi.fn(async () => {});
    const fakeAudio = Object.assign(new FakeAudioElement(), {
      setSinkId: setSinkIdSpy,
    }) as unknown as HTMLAudioElement;

    const player = new Html5AudioPlayer(() => fakeAudio);
    await player.setSinkId('speaker-hdmi-1');
    await player.unlockFromGesture();
    expect(setSinkIdSpy).toHaveBeenCalledWith('speaker-hdmi-1');
    await player.setSinkId('speaker-usb-2');
    expect(setSinkIdSpy).toHaveBeenCalledWith('speaker-usb-2');
    player.dispose();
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

    const stateCallbacks: Array<
      (state: {
        paused: boolean;
        position: number;
        track_window?: { current_track?: { uri?: string } };
      } | null) => void
    > = [];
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

    await spotifyPlayer.unlockFromGesture();
    expect(createdPlayers).toHaveLength(1);
    expect(createdPlayers[0]!.activateElement).toHaveBeenCalledTimes(1);

    await expect(
      spotifyPlayer.loadAndPlay('spotify:track:abc', 0, { onPlaying: vi.fn() }),
    ).rejects.toThrow('Device not found');
    expect(createdPlayers[0]!.disconnect).toHaveBeenCalledTimes(1);
    expect(createdPlayers).toHaveLength(2);
    expect(startRemotePlayback).toHaveBeenNthCalledWith(
      1,
      'dev-stale-1',
      'spotify-token',
      'spotify:track:abc',
      0,
    );
    expect(startRemotePlayback).toHaveBeenNthCalledWith(
      2,
      'dev-stale-2',
      'spotify-token',
      'spotify:track:abc',
      0,
    );

    await spotifyPlayer.unlockFromGesture();
    expect(createdPlayers[1]!.disconnect).toHaveBeenCalledTimes(1);
    expect(createdPlayers).toHaveLength(3);
    expect(createdPlayers[2]!.activateElement).toHaveBeenCalledTimes(1);

    await spotifyPlayer.loadAndPlay('spotify:track:abc', 0, { onPlaying: vi.fn() });
    expect(startRemotePlayback).toHaveBeenNthCalledWith(
      3,
      'dev-fresh-3',
      'spotify-token',
      'spotify:track:abc',
      0,
    );

    spotifyPlayer.dispose();
  });
});
