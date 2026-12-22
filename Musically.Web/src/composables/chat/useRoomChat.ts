import { computed, onScopeDispose, ref, shallowRef } from 'vue';
import type { GameHubClient } from '@/services/gameHubClient';
import {
  ChatChannel,
  type ChatMessageRejectedDto,
  type RoomChatMessageDto,
} from '@/types/game';

const MAX_PUBLIC_CLIENT_MESSAGES = 100;
const MAX_DIRECT_CLIENT_MESSAGES = 50;

export interface UseRoomChatOptions {
  hub: GameHubClient;
  role: 'player' | 'host';
  getRoomCode: () => string | null;
  getPlayerSessionId?: () => string;
  getHostToken?: () => string | null;
  isPublicVisible?: () => boolean;
  isDirectVisible?: () => boolean;
}

/**
 * Shared state manager for ephemeral Room Chat & Direct-to-Host messaging (#68).
 * Pulls caller-scoped history via `GetRoomChatHistory` / `GetHostRoomChatHistory` on connect/reconnect.
 */
export function useRoomChat(options: UseRoomChatOptions) {
  const publicMessages = ref<RoomChatMessageDto[]>([]);
  const directMessages = ref<RoomChatMessageDto[]>([]);
  const mutedPlayerIds = ref<string[]>([]);
  const isCallerMuted = shallowRef(false);
  const unreadPublicCount = shallowRef(0);
  const unreadDirectCount = shallowRef(0);
  const lastRejection = ref<ChatMessageRejectedDto | null>(null);
  const sending = shallowRef(false);
  const loadingHistory = shallowRef(false);

  const totalUnreadCount = computed(() => unreadPublicCount.value + unreadDirectCount.value);
  const unresolvedDirectCount = computed(
    () => directMessages.value.filter((m) => !m.isHost && !m.isResolved).length,
  );

  function appendBounded(list: RoomChatMessageDto[], message: RoomChatMessageDto, max: number): RoomChatMessageDto[] {
    if (list.some((existing) => existing.messageId === message.messageId)) {
      return list;
    }
    const next = [...list, message];
    return next.length > max ? next.slice(next.length - max) : next;
  }

  function clearPublicUnread(): void {
    unreadPublicCount.value = 0;
  }

  function clearDirectUnread(): void {
    unreadDirectCount.value = 0;
  }

  function clearRejection(): void {
    lastRejection.value = null;
  }

  function reset(): void {
    publicMessages.value = [];
    directMessages.value = [];
    mutedPlayerIds.value = [];
    isCallerMuted.value = false;
    unreadPublicCount.value = 0;
    unreadDirectCount.value = 0;
    lastRejection.value = null;
  }

  async function loadHistory(): Promise<void> {
    const roomCode = options.getRoomCode();
    if (!roomCode) {
      reset();
      return;
    }

    loadingHistory.value = true;
    try {
      const history =
        options.role === 'host'
          ? await options.hub.chat.getHostRoomChatHistory(roomCode, options.getHostToken?.() ?? '')
          : await options.hub.chat.getRoomChatHistory(roomCode, options.getPlayerSessionId?.() ?? '');

      publicMessages.value = history.publicMessages;
      directMessages.value = history.directMessages;
      mutedPlayerIds.value = history.mutedPlayerIds;
      isCallerMuted.value = history.isCallerMuted;
    } catch {
      // Non-fatal: live events continue flowing once room is ready.
    } finally {
      loadingHistory.value = false;
    }
  }

  async function sendPlayerMessage(text: string, channel: ChatChannel): Promise<boolean> {
    const roomCode = options.getRoomCode();
    const sid = options.getPlayerSessionId?.() ?? '';
    if (!roomCode || !sid || sending.value) {
      return false;
    }

    lastRejection.value = null;
    sending.value = true;
    try {
      const outcome = await options.hub.chat.sendRoomChatMessage(roomCode, sid, text, channel);
      if (!outcome.accepted) {
        if (outcome.rejection) {
          lastRejection.value = outcome.rejection;
        }
        return false;
      }
      if (outcome.message) {
        if (channel === ChatChannel.Public) {
          publicMessages.value = appendBounded(publicMessages.value, outcome.message, MAX_PUBLIC_CLIENT_MESSAGES);
        } else {
          directMessages.value = appendBounded(directMessages.value, outcome.message, MAX_DIRECT_CLIENT_MESSAGES);
        }
      }
      return true;
    } catch (err) {
      lastRejection.value = {
        channel,
        reasonCode: 'SendFailed',
        message: err instanceof Error ? err.message : 'Failed to send message.',
      };
      return false;
    } finally {
      sending.value = false;
    }
  }

  async function sendHostMessage(
    text: string,
    recipientPlayerId: string | null = null,
    replyToMessageId: string | null = null,
  ): Promise<boolean> {
    const roomCode = options.getRoomCode();
    const hostToken = options.getHostToken?.() ?? '';
    if (!roomCode || !hostToken || sending.value) {
      return false;
    }

    lastRejection.value = null;
    sending.value = true;
    try {
      const outcome = await options.hub.chat.sendHostChatMessage(
        roomCode,
        hostToken,
        text,
        recipientPlayerId,
        replyToMessageId,
      );
      if (!outcome.accepted) {
        if (outcome.rejection) {
          lastRejection.value = outcome.rejection;
        }
        return false;
      }
      if (outcome.message) {
        if (recipientPlayerId) {
          directMessages.value = appendBounded(directMessages.value, outcome.message, MAX_DIRECT_CLIENT_MESSAGES);
        } else {
          publicMessages.value = appendBounded(publicMessages.value, outcome.message, MAX_PUBLIC_CLIENT_MESSAGES);
        }
      }
      return true;
    } catch (err) {
      lastRejection.value = {
        channel: recipientPlayerId ? ChatChannel.DirectToHost : ChatChannel.Public,
        reasonCode: 'SendFailed',
        message: err instanceof Error ? err.message : 'Failed to send message.',
      };
      return false;
    } finally {
      sending.value = false;
    }
  }

  async function resolveDirectMessage(messageId: string, isResolved = true): Promise<void> {
    const roomCode = options.getRoomCode();
    const hostToken = options.getHostToken?.() ?? '';
    if (!roomCode || !hostToken) {
      return;
    }

    try {
      await options.hub.chat.resolveDirectMessage(roomCode, hostToken, messageId, isResolved);
      directMessages.value = directMessages.value.map((m) =>
        m.messageId === messageId ? { ...m, isResolved } : m,
      );
    } catch {
      // Surface through host UI only if needed; server event stays authoritative.
    }
  }

  async function setPlayerChatMute(playerId: string, isMuted: boolean): Promise<void> {
    const roomCode = options.getRoomCode();
    const hostToken = options.getHostToken?.() ?? '';
    if (!roomCode || !hostToken) {
      return;
    }

    const updated = await options.hub.chat.setPlayerChatMute(roomCode, hostToken, playerId, isMuted);
    applyMuteUpdate(updated.playerId, updated.isMuted);
  }

  function applyMuteUpdate(playerId: string, isMuted: boolean): void {
    const next = new Set(mutedPlayerIds.value);
    if (isMuted) {
      next.add(playerId);
    } else {
      next.delete(playerId);
    }
    mutedPlayerIds.value = Array.from(next);
    if (options.role === 'player') {
      isCallerMuted.value = isMuted;
    }
  }

  function isPlayerMuted(playerId: string): boolean {
    return mutedPlayerIds.value.includes(playerId);
  }

  const unsubscribers = [
    options.hub.on('RoomChatMessageReceived', (message) => {
      publicMessages.value = appendBounded(publicMessages.value, message, MAX_PUBLIC_CLIENT_MESSAGES);
      const visible = options.isPublicVisible?.() ?? false;
      if (!visible) {
        if (options.role === 'host' && !message.isHost) {
          unreadPublicCount.value += 1;
        } else if (options.role === 'player' && message.isHost) {
          unreadPublicCount.value += 1;
        }
      }
    }),
    options.hub.on('DirectChatMessageReceived', (message) => {
      directMessages.value = appendBounded(directMessages.value, message, MAX_DIRECT_CLIENT_MESSAGES);
      const visible = options.isDirectVisible?.() ?? false;
      if (!visible) {
        if (options.role === 'host' && !message.isHost) {
          unreadDirectCount.value += 1;
        } else if (options.role === 'player' && message.isHost) {
          unreadDirectCount.value += 1;
        }
      }
    }),
    options.hub.on('DirectChatMessageResolved', (messageId, isResolved) => {
      directMessages.value = directMessages.value.map((m) =>
        m.messageId === messageId ? { ...m, isResolved } : m,
      );
    }),
    options.hub.on('ChatMessageRejected', (rejection) => {
      lastRejection.value = rejection;
    }),
    options.hub.on('RoomChatMuteUpdated', (mute) => {
      applyMuteUpdate(mute.playerId, mute.isMuted);
    }),
    options.hub.onReconnected(() => {
      if (options.getRoomCode()) {
        void loadHistory();
      }
    }),
  ];

  onScopeDispose(() => {
    for (const unsub of unsubscribers) {
      unsub();
    }
  });

  return {
    publicMessages,
    directMessages,
    mutedPlayerIds,
    isCallerMuted,
    unreadPublicCount,
    unreadDirectCount,
    totalUnreadCount,
    unresolvedDirectCount,
    lastRejection,
    sending,
    loadingHistory,
    loadHistory,
    sendPlayerMessage,
    sendHostMessage,
    resolveDirectMessage,
    setPlayerChatMute,
    isPlayerMuted,
    clearPublicUnread,
    clearDirectUnread,
    clearRejection,
    reset,
  };
}
