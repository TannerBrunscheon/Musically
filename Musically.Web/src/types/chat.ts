export enum ChatChannel {
  Public = 0,
  DirectToHost = 1,
}

export interface ChatOptionsDto {
  enabled: boolean;
  allowPublicChatDuringActivePlay: boolean;
  globalMute: boolean;
}

export const DEFAULT_CHAT_OPTIONS: ChatOptionsDto = {
  enabled: true,
  allowPublicChatDuringActivePlay: true,
  globalMute: false,
};

export interface RoomChatMessageDto {
  messageId: string;
  channel: ChatChannel;
  senderPlayerId?: string | null;
  senderDisplayName: string;
  isHost: boolean;
  recipientPlayerId?: string | null;
  replyToMessageId?: string | null;
  text: string;
  sentAtUtc: string;
  isResolved: boolean;
}

export interface RoomChatHistoryDto {
  publicMessages: RoomChatMessageDto[];
  directMessages: RoomChatMessageDto[];
  mutedPlayerIds: string[];
  isCallerMuted: boolean;
}

export interface ChatMessageRejectedDto {
  channel: ChatChannel;
  reasonCode: string;
  message: string;
  cooldownMs?: number;
}

export interface RoomChatMuteUpdatedDto {
  playerId: string;
  isMuted: boolean;
}

export interface ChatSendOutcomeDto {
  accepted: boolean;
  message?: RoomChatMessageDto | null;
  rejection?: ChatMessageRejectedDto | null;
}

