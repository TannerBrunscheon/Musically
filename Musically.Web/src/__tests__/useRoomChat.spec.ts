import { effectScope } from 'vue';
import { describe, expect, it, vi } from 'vitest';
import { useRoomChat } from '@/composables/chat/useRoomChat';
import type { GameHubClient } from '@/services/gameHubClient';
import { ChatChannel, type RoomChatMessageDto } from '@/types/game';

function createFakeHub() {
  const listeners = new Map<string, Set<(...args: unknown[]) => void>>();
  const reconnectHandlers = new Set<() => void>();

  const hub = {
    on(event: string, handler: (...args: unknown[]) => void) {
      if (!listeners.has(event)) {
        listeners.set(event, new Set());
      }
      listeners.get(event)!.add(handler);
      return () => {
        listeners.get(event)?.delete(handler);
      };
    },
    onReconnected(cb: () => void) {
      reconnectHandlers.add(cb);
      return () => {
        reconnectHandlers.delete(cb);
      };
    },
    chat: {
      sendRoomChatMessage: vi.fn(),
      sendHostChatMessage: vi.fn(),
      resolveDirectMessage: vi.fn(),
      getHostRoomChatHistory: vi.fn().mockResolvedValue({
        publicMessages: [],
        directMessages: [],
        mutedPlayerIds: [],
        isCallerMuted: false,
      }),
      getRoomChatHistory: vi.fn().mockResolvedValue({
        publicMessages: [],
        directMessages: [],
        mutedPlayerIds: [],
        isCallerMuted: false,
      }),
      setPlayerChatMute: vi.fn(),
    },
  };

  function emit(event: string, ...args: unknown[]) {
    for (const handler of listeners.get(event) ?? []) {
      handler(...args);
    }
  }

  function triggerReconnect() {
    for (const cb of reconnectHandlers) {
      cb();
    }
  }

  return { hub: hub as unknown as GameHubClient, raw: hub, emit, triggerReconnect };
}

const sampleMessage = (overrides: Partial<RoomChatMessageDto> = {}): RoomChatMessageDto => ({
  messageId: 'msg-1',
  channel: ChatChannel.Public,
  senderPlayerId: 'p-1',
  senderDisplayName: 'Alice',
  isHost: false,
  recipientPlayerId: null,
  replyToMessageId: null,
  text: 'Hello!',
  sentAtUtc: '2026-12-21T18:00:00Z',
  isResolved: false,
  ...overrides,
});

describe('useRoomChat', () => {
  it('tracks unread counters and pulls history on reconnect', async () => {
    const fake = createFakeHub();
    const scope = effectScope();
    const chat = scope.run(() =>
      useRoomChat({
        hub: fake.hub,
        role: 'host',
        getRoomCode: () => 'ROOM1',
        getHostToken: () => 'token',
        isPublicVisible: () => false,
        isDirectVisible: () => false,
      }),
    )!;

    fake.emit('RoomChatMessageReceived', sampleMessage({ messageId: 'm1' }));
    fake.emit('DirectChatMessageReceived', sampleMessage({ messageId: 'm2', channel: ChatChannel.DirectToHost }));
    expect(chat.unreadPublicCount.value).toBe(1);
    expect(chat.unreadDirectCount.value).toBe(1);
    expect(chat.totalUnreadCount.value).toBe(2);

    chat.clearPublicUnread();
    chat.clearDirectUnread();
    expect(chat.totalUnreadCount.value).toBe(0);

    fake.triggerReconnect();
    await Promise.resolve();
    expect(fake.raw.chat.getHostRoomChatHistory).toHaveBeenCalledWith('ROOM1', 'token');
    scope.stop();
  });

  it('surfaces rejection notices without adding blocked messages', async () => {
    const fake = createFakeHub();
    fake.raw.chat.sendRoomChatMessage.mockResolvedValue({
      accepted: false,
      rejection: {
        channel: ChatChannel.Public,
        reasonCode: 'SpoilerBlocked',
        message: 'Blocked: your message may spoil the active song title or artist.',
      },
    });

    const scope = effectScope();
    const chat = scope.run(() =>
      useRoomChat({
        hub: fake.hub,
        role: 'player',
        getRoomCode: () => 'ROOM1',
        getPlayerSessionId: () => 'sid-1',
      }),
    )!;

    const ok = await chat.sendPlayerMessage('Bohemian Rhapsody', ChatChannel.Public);
    expect(ok).toBe(false);
    expect(chat.publicMessages.value).toHaveLength(0);
    expect(chat.lastRejection.value?.reasonCode).toBe('SpoilerBlocked');
    scope.stop();
  });
});
