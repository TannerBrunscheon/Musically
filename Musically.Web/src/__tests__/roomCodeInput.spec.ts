import { describe, expect, it } from 'vitest';
import { createSSRApp } from 'vue';
import { renderToString } from 'vue/server-renderer';
import RoomCodeInput from '@/components/shared/RoomCodeInput.vue';

describe('RoomCodeInput', () => {
  it('renders 6 slots, marks filled slots, and forwards id/aria-label/enterkeyhint', async () => {
    const app = createSSRApp(RoomCodeInput, {
      id: 'playerRoomCode',
      modelValue: 'ab12!',
      ariaLabel: 'Room Code',
      enterKeyHint: 'next',
      required: true,
    });

    const html = await renderToString(app);
    const slotCount = (html.match(/class="cp-code-slot/g) ?? []).length;
    const filledCount = (html.match(/cp-code-slot--filled/g) ?? []).length;

    expect(slotCount).toBe(6);
    expect(filledCount).toBe(4);
    expect(html).toContain('id="playerRoomCode"');
    expect(html).toContain('aria-label="Room Code"');
    expect(html).toContain('enterkeyhint="next"');
    expect(html).toContain('required');
    expect(html).toContain('cp-code-group');
  });

  it('renders empty unfilled slots when modelValue is blank', async () => {
    const app = createSSRApp(RoomCodeInput, { modelValue: '' });
    const html = await renderToString(app);

    expect((html.match(/class="cp-code-slot/g) ?? []).length).toBe(6);
    expect(html).not.toContain('cp-code-slot--filled');
  });
});
