import { describe, expect, it } from 'vitest';
import { createTestRouter } from '@/__tests__/helpers/testRouter';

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

    await r.push('/replay/PLAY');
    expect(r.currentRoute.value.name).toBe('replay');
    expect(r.currentRoute.value.params.roomCode).toBe('PLAY');

    await r.push('/profile');
    expect(r.currentRoute.value.name).toBe('profile');

    await r.push('/non-existent-route');
    expect(r.currentRoute.value.name).toBe('home');
  });
});
