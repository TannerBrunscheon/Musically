import { fetchJson } from '@/utils/sessionStorage';
import {
  SpotifyPlaybackApiError,
  type SpotifySdkConstructor,
  type SpotifyTokenResponse,
} from '@/audio/spotify/spotifyTypes';

const SPOTIFY_SDK_SCRIPT_URL = 'https://sdk.scdn.co/spotify-player.js';
export const DEFAULT_SPOTIFY_RETRY_DELAYS_MS = [250, 500, 1000];

interface SpotifyWindow extends Window {
  Spotify?: {
    Player?: SpotifySdkConstructor;
  };
  onSpotifyWebPlaybackSDKReady?: () => void;
}

/**
 * Checks whether the current browser supports Widevine EME/DRM required by the Spotify Web Playback SDK.
 */
export async function isSpotifyDrmSupported(): Promise<boolean> {
  if (typeof navigator === 'undefined' || typeof navigator.requestMediaKeySystemAccess !== 'function') {
    return false;
  }

  try {
    await navigator.requestMediaKeySystemAccess('com.widevine.alpha', [
      {
        initDataTypes: ['cenc'],
        audioCapabilities: [
          {
            contentType: 'audio/mp4; codecs="mp4a.40.2"',
          },
        ],
      },
    ]);
    return true;
  } catch {
    return false;
  }
}

export async function fetchSpotifyAccessToken(): Promise<string> {
  const response = await fetchJson<SpotifyTokenResponse>('/api/music/spotify/token');
  if (!response?.accessToken) {
    throw new Error('Spotify access token response was empty.');
  }
  return response.accessToken;
}

export async function defaultGetSpotifySdkConstructor(): Promise<SpotifySdkConstructor> {
  const win = window as SpotifyWindow;
  if (win.Spotify?.Player) {
    return win.Spotify.Player;
  }

  return new Promise<SpotifySdkConstructor>((resolve, reject) => {
    const existingScript = document.querySelector<HTMLScriptElement>(
      `script[src="${SPOTIFY_SDK_SCRIPT_URL}"]`,
    );

    const prevCallback = win.onSpotifyWebPlaybackSDKReady;
    win.onSpotifyWebPlaybackSDKReady = () => {
      prevCallback?.();
      if (win.Spotify?.Player) {
        resolve(win.Spotify.Player);
      } else {
        reject(new Error('Spotify Web Playback SDK loaded without Spotify.Player.'));
      }
    };

    if (!existingScript) {
      const script = document.createElement('script');
      script.src = SPOTIFY_SDK_SCRIPT_URL;
      script.async = true;
      script.onerror = () => reject(new Error('Failed to load Spotify Web Playback SDK script.'));
      document.head.appendChild(script);
    }
  });
}

export function waitMs(ms: number): Promise<void> {
  return new Promise((resolve) => setTimeout(resolve, ms));
}

export function isDeviceNotFoundError(err: unknown): boolean {
  if (err instanceof SpotifyPlaybackApiError) {
    return err.status === 404;
  }
  return err instanceof Error && /\b404\b|device not found/i.test(err.message);
}

async function readSpotifyErrorMessage(response: Response): Promise<string | null> {
  try {
    const body = (await response.json()) as { error?: { message?: string } };
    const message = body?.error?.message?.trim();
    return message ? message : null;
  } catch {
    return null;
  }
}

async function transferSpotifyPlaybackDevice(deviceId: string, accessToken: string): Promise<void> {
  try {
    await fetch('https://api.spotify.com/v1/me/player', {
      method: 'PUT',
      headers: {
        Authorization: `Bearer ${accessToken}`,
        'Content-Type': 'application/json',
      },
      body: JSON.stringify({
        device_ids: [deviceId],
        play: false,
      }),
    });
  } catch {
    // Ignore transient transfer failures; the subsequent /play attempt determines outcome.
  }
}

async function sendSpotifyPlayRequest(
  deviceId: string,
  accessToken: string,
  playbackUri: string,
  positionMs: number,
): Promise<Response> {
  return fetch(
    `https://api.spotify.com/v1/me/player/play?device_id=${encodeURIComponent(deviceId)}`,
    {
      method: 'PUT',
      headers: {
        Authorization: `Bearer ${accessToken}`,
        'Content-Type': 'application/json',
      },
      body: JSON.stringify({
        uris: [playbackUri],
        position_ms: Math.max(0, Math.round(positionMs)),
      }),
    },
  );
}

export async function defaultStartSpotifyPlayback(
  deviceId: string,
  accessToken: string,
  playbackUri: string,
  positionMs: number,
  delay: (ms: number) => Promise<void> = waitMs,
  retryDelaysMs: readonly number[] = DEFAULT_SPOTIFY_RETRY_DELAYS_MS,
): Promise<void> {
  let response = await sendSpotifyPlayRequest(deviceId, accessToken, playbackUri, positionMs);
  if (response.ok) {
    return;
  }

  // Newly ready Spotify Web Playback SDK devices can return 404 briefly before Spotify Connect
  // finishes device registration or until playback is explicitly transferred to the device.
  if (response.status === 404) {
    for (const delayMs of retryDelaysMs) {
      await transferSpotifyPlaybackDevice(deviceId, accessToken);
      if (delayMs > 0) {
        await delay(delayMs);
      }
      response = await sendSpotifyPlayRequest(deviceId, accessToken, playbackUri, positionMs);
      if (response.ok) {
        return;
      }
      if (response.status !== 404) {
        break;
      }
    }
  }

  const detail = await readSpotifyErrorMessage(response);
  throw new SpotifyPlaybackApiError(
    response.status,
    detail
      ? `Spotify playback transfer failed with status ${response.status}: ${detail}`
      : `Spotify playback transfer failed with status ${response.status}.`,
  );
}
