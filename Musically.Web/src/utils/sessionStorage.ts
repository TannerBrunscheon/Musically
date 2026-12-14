import type { ApiErrorResponse } from '@/types/game';

export const PLAYER_SESSION_STORAGE_KEY = 'musically.playerSessionId';
export const HOST_TOKEN_STORAGE_PREFIX = 'musically.hostToken.';
export const DISPLAY_TOKEN_STORAGE_PREFIX = 'musically.displayToken.';

const UUID_V4_REGEX = /^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/;

/**
 * Error thrown by `fetchJson` when the server responds with a non-2xx HTTP status.
 */
export class HttpError extends Error {
  readonly status: number;
  readonly errorCode?: string;
  readonly body?: unknown;

  constructor(status: number, message: string, errorCode?: string, body?: unknown) {
    super(message);
    this.name = 'HttpError';
    this.status = status;
    this.errorCode = errorCode;
    this.body = body;
  }
}

/**
 * Returns true when `value` is a canonical lowercase RFC 4122 UUIDv4 string.
 */
export function isValidUuidV4(value: string | null | undefined): value is string {
  if (!value) {
    return false;
  }

  return UUID_V4_REGEX.test(value.trim().toLowerCase());
}

/**
 * Normalizes a room code to trimmed uppercase for consistent session storage keys.
 */
export function normalizeRoomCode(roomCode: string): string {
  return roomCode.trim().toUpperCase();
}

function getHostTokenStorageKey(roomCode: string): string {
  return `${HOST_TOKEN_STORAGE_PREFIX}${normalizeRoomCode(roomCode)}`;
}

function getDisplayTokenStorageKey(roomCode: string): string {
  return `${DISPLAY_TOKEN_STORAGE_PREFIX}${normalizeRoomCode(roomCode)}`;
}

/**
 * Returns the persistent guest player session ID from `localStorage`, generating
 * and validating a canonical lowercase UUIDv4 via `crypto.randomUUID()` when missing or invalid.
 */
export function getOrCreatePlayerSessionId(): string {
  const existing = globalThis.localStorage?.getItem(PLAYER_SESSION_STORAGE_KEY);
  if (existing) {
    const normalized = existing.trim().toLowerCase();
    if (isValidUuidV4(normalized)) {
      if (normalized !== existing) {
        globalThis.localStorage.setItem(PLAYER_SESSION_STORAGE_KEY, normalized);
      }
      return normalized;
    }
  }

  if (typeof globalThis.crypto?.randomUUID !== 'function') {
    throw new Error('crypto.randomUUID() is required to generate a player session ID.');
  }

  const generated = globalThis.crypto.randomUUID().toLowerCase();
  if (!isValidUuidV4(generated)) {
    throw new Error('Generated player session ID is not a valid UUIDv4.');
  }

  globalThis.localStorage?.setItem(PLAYER_SESSION_STORAGE_KEY, generated);
  return generated;
}

/**
 * Reads the secret host token for `roomCode` from `sessionStorage` (case-insensitive room code).
 */
export function getHostToken(roomCode: string): string | null {
  const normalized = normalizeRoomCode(roomCode);
  if (!normalized) {
    return null;
  }

  const token = globalThis.sessionStorage?.getItem(getHostTokenStorageKey(normalized));
  return token && token.length > 0 ? token : null;
}

/**
 * Persists the secret host token for `roomCode` in `sessionStorage` (case-insensitive room code).
 */
export function setHostToken(roomCode: string, token: string): void {
  const normalized = normalizeRoomCode(roomCode);
  if (!normalized || !token.trim()) {
    return;
  }

  globalThis.sessionStorage?.setItem(getHostTokenStorageKey(normalized), token);
}

/**
 * Removes any stored host token for `roomCode` from `sessionStorage`.
 */
export function clearHostToken(roomCode: string): void {
  const normalized = normalizeRoomCode(roomCode);
  if (!normalized) {
    return;
  }

  globalThis.sessionStorage?.removeItem(getHostTokenStorageKey(normalized));
}

export function getDisplayToken(roomCode: string): string | null {
  const normalized = normalizeRoomCode(roomCode);
  if (!normalized) {
    return null;
  }

  const token = globalThis.sessionStorage?.getItem(getDisplayTokenStorageKey(normalized));
  return token && token.length > 0 ? token : null;
}

export function setDisplayToken(roomCode: string, token: string): void {
  const normalized = normalizeRoomCode(roomCode);
  if (!normalized || !token.trim()) {
    return;
  }

  globalThis.sessionStorage?.setItem(getDisplayTokenStorageKey(normalized), token);
}

export function clearDisplayToken(roomCode: string): void {
  const normalized = normalizeRoomCode(roomCode);
  if (!normalized) {
    return;
  }

  globalThis.sessionStorage?.removeItem(getDisplayTokenStorageKey(normalized));
}

/**
 * Builds the read-only Stage Display URL (`/stage/{ROOM}?dt={TOKEN}`) for a room.
 */
export function buildStageDisplayUrl(
  origin: string,
  roomCode: string,
  displayToken: string | null | undefined,
): string {
  const normalized = normalizeRoomCode(roomCode);
  if (!normalized || !displayToken?.trim()) {
    return '';
  }

  const cleanOrigin = origin.replace(/\/+$/, '');
  return `${cleanOrigin}/stage/${encodeURIComponent(normalized)}?dt=${encodeURIComponent(displayToken.trim())}`;
}

/**
 * Executes a same-origin credentialed `fetch` with CSRF defense headers (`X-Requested-With: fetch`)
 * and parses the JSON response, throwing `HttpError` on non-2xx statuses.
 */
export async function fetchJson<T>(url: string, init?: RequestInit): Promise<T> {
  const headers = new Headers(init?.headers);
  if (!headers.has('X-Requested-With')) {
    headers.set('X-Requested-With', 'fetch');
  }

  if (init?.body !== undefined && typeof init.body === 'string' && !headers.has('Content-Type')) {
    headers.set('Content-Type', 'application/json');
  }

  const response = await fetch(url, {
    ...init,
    credentials: 'include',
    headers,
  });

  if (!response.ok) {
    let parsedBody: unknown;
    let errorCode: string | undefined;
    let message = `Request failed with status ${response.status}`;

    try {
      const text = await response.text();
      if (text) {
        parsedBody = JSON.parse(text) as ApiErrorResponse;
        if (parsedBody && typeof parsedBody === 'object') {
          const apiErr = parsedBody as ApiErrorResponse;
          errorCode = apiErr.error;
          if (apiErr.message) {
            message = apiErr.message;
          } else if (apiErr.error) {
            message = apiErr.error;
          }
        }
      }
    } catch {
      // Ignore non-JSON error bodies and keep HTTP status message.
    }

    throw new HttpError(response.status, message, errorCode, parsedBody);
  }

  if (response.status === 204) {
    return undefined as T;
  }

  const text = await response.text();
  if (!text) {
    return undefined as T;
  }

  return JSON.parse(text) as T;
}
