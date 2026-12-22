<script setup lang="ts">
import HostChatPanel from '@/components/host/live/HostChatPanel.vue';
import type { LiveSolveFeedEntry, RoomChatMessageDto } from '@/types/game';

defineProps<{
  activeTab: 'solve' | 'public' | 'direct';
  liveSolveFeed: readonly LiveSolveFeedEntry[];
  publicChatMessages: readonly RoomChatMessageDto[];
  directChatMessages: readonly RoomChatMessageDto[];
  unreadPublicChatCount: number;
  unreadDirectChatCount: number;
  mutedChatPlayerIds: readonly string[];
  chatSending: boolean;
}>();

const emit = defineEmits<{
  'select-tab': [tab: 'solve' | 'public' | 'direct'];
  'send-chat-announcement': [text: string];
  'send-chat-reply': [text: string, recipientPlayerId: string, replyToMessageId: string];
  'resolve-chat-message': [messageId: string, isResolved: boolean];
  'toggle-chat-mute': [playerId: string, isMuted: boolean];
}>();
</script>

<template>
  <section class="ms-card p-3 p-md-4">
    <div class="d-flex justify-content-between align-items-center mb-3 gap-2 flex-wrap">
      <div class="btn-group btn-group-sm" role="tablist" aria-label="Live Console Feed Tabs">
        <button
          type="button"
          role="tab"
          class="btn"
          :class="activeTab === 'solve' ? 'btn-warning text-dark fw-semibold' : 'ms-btn-ghost'"
          :aria-selected="activeTab === 'solve'"
          data-testid="host-feed-tab-solve"
          @click="emit('select-tab', 'solve')"
        >
          Solve Feed
          <span class="ms-1 font-monospace small">({{ liveSolveFeed.length }})</span>
        </button>
        <button
          type="button"
          role="tab"
          class="btn"
          :class="activeTab === 'public' ? 'btn-warning text-dark fw-semibold' : 'ms-btn-ghost'"
          :aria-selected="activeTab === 'public'"
          data-testid="host-feed-tab-public-chat"
          @click="emit('select-tab', 'public')"
        >
          Room Chat
          <span
            v-if="unreadPublicChatCount > 0"
            class="badge text-bg-danger ms-1"
            data-testid="host-unread-public-chat"
          >
            {{ unreadPublicChatCount }}
          </span>
        </button>
        <button
          type="button"
          role="tab"
          class="btn"
          :class="activeTab === 'direct' ? 'btn-info text-dark fw-semibold' : 'ms-btn-ghost'"
          :aria-selected="activeTab === 'direct'"
          data-testid="host-feed-tab-direct-inbox"
          @click="emit('select-tab', 'direct')"
        >
          Inbox
          <span
            v-if="unreadDirectChatCount > 0"
            class="badge text-bg-danger ms-1"
            data-testid="host-unread-direct-inbox"
          >
            {{ unreadDirectChatCount }}
          </span>
        </button>
      </div>
    </div>

    <template v-if="activeTab === 'solve'">
      <p v-if="liveSolveFeed.length === 0" class="text-secondary small mb-0">
        Correct Title &amp; Artist solves appear here in real time.
      </p>

      <ul v-else class="list-group list-group-flush ms-solve-feed">
        <li
          v-for="entry in liveSolveFeed"
          :key="entry.id"
          class="list-group-item bg-transparent text-light border-secondary-subtle px-0 py-2 d-flex justify-content-between align-items-center gap-2"
        >
          <div class="min-w-0">
            <div class="fw-semibold text-truncate">{{ entry.displayName }}</div>
            <div class="small text-secondary">
              <span class="text-capitalize">{{ entry.target }}</span>
              <span v-if="entry.fullySolved" class="text-success"> &middot; Both solved</span>
              <span> &middot; {{ (entry.solveTimeMs / 1000).toFixed(1) }}s</span>
            </div>
          </div>
          <div class="text-end flex-shrink-0">
            <div class="fw-bold text-warning">+{{ entry.pointsAwarded }}</div>
            <div class="small text-secondary">{{ entry.totalScore }} pts</div>
          </div>
        </li>
      </ul>
    </template>

    <HostChatPanel
      v-else-if="activeTab === 'public'"
      mode="public"
      :messages="publicChatMessages"
      :muted-player-ids="mutedChatPlayerIds"
      :sending="chatSending"
      @send-announcement="emit('send-chat-announcement', $event)"
      @toggle-mute="(playerId, isMuted) => emit('toggle-chat-mute', playerId, isMuted)"
    />

    <HostChatPanel
      v-else
      mode="direct"
      :messages="directChatMessages"
      :muted-player-ids="mutedChatPlayerIds"
      :sending="chatSending"
      @send-reply="(text, recipientPlayerId, replyToMessageId) => emit('send-chat-reply', text, recipientPlayerId, replyToMessageId)"
      @resolve="(messageId, isResolved) => emit('resolve-chat-message', messageId, isResolved)"
      @toggle-mute="(playerId, isMuted) => emit('toggle-chat-mute', playerId, isMuted)"
    />
  </section>
</template>

<style scoped>
.ms-solve-feed {
  max-height: 22rem;
  overflow-y: auto;
}
</style>
