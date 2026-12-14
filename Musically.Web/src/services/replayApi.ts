import type { GameTapeReplayDto } from '@/types/replay';

export type ReplayFetchOutcome =
  | { status: 'ok'; replay: GameTapeReplayDto }
  | { status: 'not_finished'; roomStatus?: string; message: string }
  | { status: 'not_found'; message: string }
  | { status: 'unavailable'; message: string }
  | { status: 'error'; message: string };

interface ApiErrorPayload {
  error?: string;
  status?: string;
  message?: string;
}

export async function fetchRoomReplay(
  roomCode: string,
  signal?: AbortSignal,
): Promise<ReplayFetchOutcome> {
  const normalizedCode = roomCode.trim().toUpperCase();
  if (!normalizedCode) {
    return { status: 'not_found', message: 'Room code is required.' };
  }

  let response: Response;
  try {
    response = await fetch(`/api/rooms/${encodeURIComponent(normalizedCode)}/replay`, {
      method: 'GET',
      credentials: 'same-origin',
      headers: { Accept: 'application/json' },
      signal,
    });
  } catch (err) {
    if (err instanceof DOMException && err.name === 'AbortError') {
      throw err;
    }

    return { status: 'error', message: 'Network error while loading game replay.' };
  }

  if (response.ok) {
    const replay = (await response.json()) as GameTapeReplayDto;
    return { status: 'ok', replay };
  }

  let payload: ApiErrorPayload | null = null;
  try {
    payload = (await response.json()) as ApiErrorPayload;
  } catch {
    payload = null;
  }

  if (response.status === 409) {
    return {
      status: 'not_finished',
      roomStatus: payload?.status,
      message: payload?.message || 'Replay unlocks once the game finishes.',
    };
  }

  if (response.status === 404) {
    if (payload?.error === 'replay_not_available') {
      return {
        status: 'unavailable',
        message: payload.message || 'Replay timeline is unavailable for this room.',
      };
    }

    return {
      status: 'not_found',
      message: payload?.message || `Room "${normalizedCode}" was not found.`,
    };
  }

  return {
    status: 'error',
    message: payload?.message || `Unable to load replay (${response.status}).`,
  };
}
