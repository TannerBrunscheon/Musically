import type { HubInvokeFn } from '@/services/hub/hubContracts';
import type {
  ChatChannel,
  ChatSendOutcomeDto,
  RoomChatHistoryDto,
  RoomChatMessageDto,
  RoomChatMuteUpdatedDto,
} from '@/types/game';

/**
 * SignalR RPC wrappers for ephemeral Room Chat & Direct-to-Host messaging (#68).
 */
export function createChatHubRpc(invoke: HubInvokeFn) {
  return {
    sendRoomChatMessage(
      roomCode: string,
      playerSessionId: string,
      messageText: string,
      channel: ChatChannel,
    ): Promise<ChatSendOutcomeDto> {
      return invoke<ChatSendOutcomeDto>(
        'SendRoomChatMessage',
        roomCode,
        playerSessionId,
        messageText,
        channel,
      );
    },

    sendHostChatMessage(
      roomCode: string,
      hostToken: string,
      messageText: string,
      recipientPlayerId: string | null = null,
      replyToMessageId: string | null = null,
    ): Promise<ChatSendOutcomeDto> {
      return invoke<ChatSendOutcomeDto>(
        'SendHostChatMessage',
        roomCode,
        hostToken,
        messageText,
        recipientPlayerId,
        replyToMessageId,
      );
    },

    resolveDirectMessage(
      roomCode: string,
      hostToken: string,
      messageId: string,
      isResolved = true,
    ): Promise<RoomChatMessageDto | null> {
      return invoke<RoomChatMessageDto | null>(
        'ResolveDirectMessage',
        roomCode,
        hostToken,
        messageId,
        isResolved,
      );
    },

    getHostRoomChatHistory(roomCode: string, hostToken: string): Promise<RoomChatHistoryDto> {
      return invoke<RoomChatHistoryDto>('GetHostRoomChatHistory', roomCode, hostToken);
    },

    getRoomChatHistory(roomCode: string, playerSessionId: string): Promise<RoomChatHistoryDto> {
      return invoke<RoomChatHistoryDto>('GetRoomChatHistory', roomCode, playerSessionId);
    },

    setPlayerChatMute(
      roomCode: string,
      hostToken: string,
      playerId: string,
      isMuted: boolean,
    ): Promise<RoomChatMuteUpdatedDto> {
      return invoke<RoomChatMuteUpdatedDto>(
        'SetPlayerChatMute',
        roomCode,
        hostToken,
        playerId,
        isMuted,
      );
    },
  };
}
