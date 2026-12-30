<script setup lang="ts">
import { computed, shallowRef } from 'vue';
import type { RoomChatMessageDto } from '@/types/game';

const props = withDefaults(
  defineProps<{
    mode: 'public' | 'direct';
    messages: readonly RoomChatMessageDto[];
    mutedPlayerIds?: readonly string[];
    sending?: boolean;
  }>(),
  {
    mutedPlayerIds: () => [],
    sending: false,
  },
);

const emit = defineEmits<{
  'send-announcement': [text: string];
  'send-reply': [text: string, recipientPlayerId: string, replyToMessageId: string];
  resolve: [messageId: string, isResolved: boolean];
  'toggle-mute': [playerId: string, isMuted: boolean];
}>();

const announcementText = shallowRef('');
const replyingToMessage = shallowRef<RoomChatMessageDto | null>(null);
const replyText = shallowRef('');

const mutedSet = computed(() => new Set(props.mutedPlayerIds));

function formatTime(iso: string): string {
  const parsed = Date.parse(iso);
  if (Number.isNaN(parsed)) {
    return '';
  }
  return new Date(parsed).toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' });
}

function submitAnnouncement(): void {
  const trimmed = announcementText.value.trim();
  if (!trimmed || props.sending) {
    return;
  }
  emit('send-announcement', trimmed);
  announcementText.value = '';
}

function startReply(message: RoomChatMessageDto): void {
  if (!message.senderPlayerId) {
    return;
  }
  replyingToMessage.value = message;
  replyText.value = '';
}

function cancelReply(): void {
  replyingToMessage.value = null;
  replyText.value = '';
}

function submitReply(): void {
  const target = replyingToMessage.value;
  const trimmed = replyText.value.trim();
  if (!target?.senderPlayerId || !trimmed || props.sending) {
    return;
  }
  emit('send-reply', trimmed, target.senderPlayerId, target.messageId);
  cancelReply();
}
</script>

<template>
  <div class="flex flex-col gap-2" :data-testid="`host-chat-panel-${mode}`">
    <div class="flex flex-col gap-2 overflow-y-auto max-h-[18rem]">
      <p v-if="messages.length === 0" class="text-ink-muted text-xs mb-0">
        {{
          mode === 'public'
            ? 'Public room chat messages appear here in real time.'
            : 'Direct messages from players appear here privately.'
        }}
      </p>

      <article
        v-for="msg in messages"
        :key="msg.messageId"
        class="ms-subcard p-2 text-xs"
        :class="[
          msg.isHost ? 'border-accent' : '',
          msg.isResolved ? 'opacity-75' : '',
        ]"
      >
        <div class="flex justify-between items-center gap-2 mb-1 flex-wrap">
          <div class="flex items-center gap-1 min-w-0">
            <span class="font-semibold truncate" :class="msg.isHost ? 'text-accent' : 'text-ink'">
              {{ msg.senderDisplayName }}
            </span>
            <span v-if="msg.isHost" class="ms-badge ms-badge-accent">Host</span>
            <span
              v-if="msg.senderPlayerId && mutedSet.has(msg.senderPlayerId)"
              class="ms-badge ms-badge-danger"
            >
              Muted
            </span>
            <span v-if="mode === 'direct' && msg.isResolved" class="ms-badge ms-badge-success">
              Resolved
            </span>
          </div>
          <span class="text-ink-muted shrink-0 text-[0.72rem]">
            {{ formatTime(msg.sentAtUtc) }}
          </span>
        </div>

        <div class="text-ink break-words mb-1">{{ msg.text }}</div>

        <div v-if="!msg.isHost && msg.senderPlayerId" class="flex flex-wrap gap-1 pt-1">
          <button
            v-if="mode === 'direct'"
            type="button"
            class="ms-btn ms-btn-sm ms-btn-ghost py-0.5 px-2 text-xs"
            data-testid="host-chat-reply-btn"
            @click="startReply(msg)"
          >
            Reply
          </button>
          <button
            v-if="mode === 'direct'"
            type="button"
            class="ms-btn ms-btn-sm ms-btn-ghost py-0.5 px-2 text-xs"
            data-testid="host-chat-resolve-btn"
            @click="emit('resolve', msg.messageId, !msg.isResolved)"
          >
            {{ msg.isResolved ? 'Reopen' : 'Resolve' }}
          </button>
          <button
            type="button"
            class="ms-btn ms-btn-sm ms-btn-ghost py-0.5 px-2 text-xs"
            :class="mutedSet.has(msg.senderPlayerId) ? 'text-success' : 'text-danger'"
            data-testid="host-chat-mute-btn"
            @click="emit('toggle-mute', msg.senderPlayerId, !mutedSet.has(msg.senderPlayerId))"
          >
            {{ mutedSet.has(msg.senderPlayerId) ? 'Unmute' : 'Mute' }}
          </button>
        </div>
      </article>
    </div>

    <form
      v-if="mode === 'public'"
      class="flex gap-2 pt-2 border-t border-white/10"
      @submit.prevent="submitAnnouncement"
    >
      <input
        v-model="announcementText"
        type="text"
        maxlength="240"
        class="ms-input ms-input-sm flex-1 min-w-0"
        placeholder="Send announcement to room..."
        aria-label="Host room chat announcement"
        :disabled="sending"
        data-testid="host-chat-announcement-input"
      />
      <button
        type="submit"
        class="ms-btn ms-btn-sm ms-btn-accent shrink-0"
        :disabled="sending || !announcementText.trim()"
        data-testid="host-chat-announcement-send-btn"
      >
        Send
      </button>
    </form>

    <form
      v-else-if="replyingToMessage"
      class="flex flex-col gap-2 pt-2 border-t border-white/10"
      @submit.prevent="submitReply"
    >
      <div class="flex justify-between items-center text-xs">
        <span class="text-info">Replying privately to {{ replyingToMessage.senderDisplayName }}</span>
        <button
          type="button"
          class="ms-btn ms-btn-sm ms-btn-ghost py-0.5 px-2 text-xs"
          @click="cancelReply"
        >
          Cancel
        </button>
      </div>
      <div class="flex gap-2">
        <input
          v-model="replyText"
          type="text"
          maxlength="240"
          class="ms-input ms-input-sm flex-1 min-w-0"
          placeholder="Private reply..."
          aria-label="Host private reply"
          :disabled="sending"
          data-testid="host-chat-reply-input"
        />
        <button
          type="submit"
          class="ms-btn ms-btn-sm ms-btn-info shrink-0"
          :disabled="sending || !replyText.trim()"
          data-testid="host-chat-reply-send-btn"
        >
          Reply
        </button>
      </div>
    </form>
  </div>
</template>
