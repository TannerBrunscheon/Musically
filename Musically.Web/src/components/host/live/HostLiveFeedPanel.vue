<script setup lang="ts">
import HostChatPanel from '@/components/host/live/HostChatPanel.vue';
import type { LiveSolveFeedEntry, RoomChatMessageDto } from '@/types/game';
import { handleTablistKeydown } from '@/utils/tablistKeys';

const FEED_TABS = ['solve', 'public', 'direct'] as const;

const props = defineProps<{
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

function handleFeedTabKeydown(event: KeyboardEvent): void {
  handleTablistKeydown(event, FEED_TABS, props.activeTab, (tab) => emit('select-tab', tab));
}
</script>

<template>
  <section class="ms-card p-3.5 md:p-4">
    <div class="flex justify-between items-center mb-3 gap-2 flex-wrap">
      <div
        class="inline-flex rounded-md overflow-hidden"
        role="tablist"
        aria-label="Live Console Feed Tabs"
        @keydown="handleFeedTabKeydown"
      >
        <button
          type="button"
          role="tab"
          class="ms-btn ms-btn-sm rounded-r-none"
          :class="activeTab === 'solve' ? 'ms-btn-accent' : 'ms-btn-ghost'"
          :aria-selected="activeTab === 'solve'"
          :tabindex="activeTab === 'solve' ? 0 : -1"
          data-testid="host-feed-tab-solve"
          @click="emit('select-tab', 'solve')"
        >
          <span>Solve Feed</span>
          <span class="font-mono text-xs">({{ liveSolveFeed.length }})</span>
        </button>
        <button
          type="button"
          role="tab"
          class="ms-btn ms-btn-sm rounded-none -ml-px"
          :class="activeTab === 'public' ? 'ms-btn-accent' : 'ms-btn-ghost'"
          :aria-selected="activeTab === 'public'"
          :tabindex="activeTab === 'public' ? 0 : -1"
          data-testid="host-feed-tab-public-chat"
          @click="emit('select-tab', 'public')"
        >
          <span>Room Chat</span>
          <span
            v-if="unreadPublicChatCount > 0"
            class="ms-badge ms-badge-danger ml-1"
            data-testid="host-unread-public-chat"
          >
            {{ unreadPublicChatCount }}
          </span>
        </button>
        <button
          type="button"
          role="tab"
          class="ms-btn ms-btn-sm rounded-l-none -ml-px"
          :class="activeTab === 'direct' ? 'ms-btn-info' : 'ms-btn-ghost'"
          :aria-selected="activeTab === 'direct'"
          :tabindex="activeTab === 'direct' ? 0 : -1"
          data-testid="host-feed-tab-direct-inbox"
          @click="emit('select-tab', 'direct')"
        >
          <span>Inbox</span>
          <span
            v-if="unreadDirectChatCount > 0"
            class="ms-badge ms-badge-danger ml-1"
            data-testid="host-unread-direct-inbox"
          >
            {{ unreadDirectChatCount }}
          </span>
        </button>
      </div>
    </div>

    <template v-if="activeTab === 'solve'">
      <p v-if="liveSolveFeed.length === 0" class="text-ink-muted text-xs mb-0">
        Correct Title &amp; Artist solves appear here in real time.
      </p>

      <ul v-else class="list-none m-0 p-0 divide-y divide-white/10 ms-solve-feed">
        <li
          v-for="entry in liveSolveFeed"
          :key="entry.id"
          class="py-2 flex justify-between items-center gap-2 text-ink"
        >
          <div class="min-w-0">
            <div class="font-semibold text-sm truncate">{{ entry.displayName }}</div>
            <div class="text-xs text-ink-muted">
              <span class="capitalize">{{ entry.target }}</span>
              <span v-if="entry.fullySolved" class="text-success"> &middot; Both solved</span>
              <span> &middot; {{ (entry.solveTimeMs / 1000).toFixed(1) }}s</span>
            </div>
          </div>
          <div class="text-right shrink-0">
            <div class="font-bold text-accent text-sm tabular-nums">+{{ entry.pointsAwarded }}</div>
            <div class="text-xs text-ink-muted tabular-nums">{{ entry.totalScore }} pts</div>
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
