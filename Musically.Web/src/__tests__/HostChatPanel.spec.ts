import { describe, expect, it } from 'vitest';
import { createSSRApp } from 'vue';
import { renderToString } from 'vue/server-renderer';
import HostChatPanel from '@/components/host/live/HostChatPanel.vue';
import { ChatChannel } from '@/types/game';

describe('HostChatPanel', () => {
  it('renders public chat log with mute controls and announcement composer', async () => {
    const app = createSSRApp(HostChatPanel, {
      mode: 'public',
      messages: [
        {
          messageId: 'm1',
          channel: ChatChannel.Public,
          senderPlayerId: 'p1',
          senderDisplayName: 'Alice',
          isHost: false,
          text: 'Fun game!',
          sentAtUtc: '2026-12-21T18:00:00Z',
          isResolved: false,
        },
      ],
      mutedPlayerIds: ['p1'],
    });

    const html = await renderToString(app);
    expect(html).toContain('Fun game!');
    expect(html).toContain('Muted');
    expect(html).toContain('Unmute');
    expect(html).toContain('Send announcement to room...');
  });

  it('renders direct-to-host inbox with reply and resolve buttons', async () => {
    const app = createSSRApp(HostChatPanel, {
      mode: 'direct',
      messages: [
        {
          messageId: 'd1',
          channel: ChatChannel.DirectToHost,
          senderPlayerId: 'p2',
          senderDisplayName: 'Bob',
          isHost: false,
          text: 'Speaker is too quiet',
          sentAtUtc: '2026-12-21T18:00:00Z',
          isResolved: false,
        },
      ],
    });

    const html = await renderToString(app);
    expect(html).toContain('Speaker is too quiet');
    expect(html).toContain('Reply');
    expect(html).toContain('Resolve');
    expect(html).toContain('Mute');
  });
});
