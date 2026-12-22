import { describe, expect, it } from 'vitest';
import { createSSRApp } from 'vue';
import { renderToString } from 'vue/server-renderer';
import PlayerChatDrawer from '@/components/player/PlayerChatDrawer.vue';
import { ChatChannel } from '@/types/game';

describe('PlayerChatDrawer', () => {
  it('renders toggle button with unread badge when closed', async () => {
    const app = createSSRApp(PlayerChatDrawer, {
      publicMessages: [],
      directMessages: [],
      unreadPublicCount: 1,
      unreadDirectCount: 2,
      initialOpen: false,
    });

    const html = await renderToString(app);
    expect(html).toContain('Chat');
    expect(html).toContain('data-testid="player-chat-unread-badge"');
    expect(html).toContain('>3<');
  });

  it('renders Room Chat and Message Host tabs, plain text messages, and rejection notices when open', async () => {
    const app = createSSRApp(PlayerChatDrawer, {
      initialOpen: true,
      publicMessages: [
        {
          messageId: 'm1',
          channel: ChatChannel.Public,
          senderPlayerId: 'p1',
          senderDisplayName: 'Alice',
          isHost: false,
          text: '<script>alert(1)</script> hi!',
          sentAtUtc: '2026-12-21T18:00:00Z',
          isResolved: false,
        },
      ],
      directMessages: [],
      lastRejection: {
        channel: ChatChannel.Public,
        reasonCode: 'SpoilerBlocked',
        message: 'Blocked: your message may spoil the active song title or artist.',
      },
    });

    const html = await renderToString(app);
    expect(html).toContain('Room Chat');
    expect(html).toContain('Message Host');
    expect(html).toContain('&lt;script&gt;alert(1)&lt;/script&gt; hi!');
    expect(html).not.toContain('<script>alert(1)</script>');
    expect(html).toContain('may spoil the active song title or artist');
  });
});
