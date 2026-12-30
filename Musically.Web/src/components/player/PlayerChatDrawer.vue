<script setup lang="ts">
import { MessageCircle, X } from '@lucide/vue';
import {
  computed,
  nextTick,
  onScopeDispose,
  shallowRef,
  useTemplateRef,
  watch,
} from 'vue';
import {
  ChatChannel,
  type ChatMessageRejectedDto,
  type RoomChatMessageDto,
} from '@/types/game';
import { handleTablistKeydown } from '@/utils/tablistKeys';

const CHAT_TABS = ['public', 'direct'] as const;
const MOBILE_QUERY = '(max-width: 767.98px)';

const props = withDefaults(
  defineProps<{
    publicMessages: readonly RoomChatMessageDto[];
    directMessages: readonly RoomChatMessageDto[];
    unreadPublicCount?: number;
    unreadDirectCount?: number;
    isCallerMuted?: boolean;
    chatEnabled?: boolean;
    allowPublicDuringActivePlay?: boolean;
    globalMute?: boolean;
    isActiveSongPhase?: boolean;
    lastRejection?: ChatMessageRejectedDto | null;
    sending?: boolean;
    initialOpen?: boolean;
    open?: boolean;
    hideMobileTrigger?: boolean;
  }>(),
  {
    unreadPublicCount: 0,
    unreadDirectCount: 0,
    isCallerMuted: false,
    chatEnabled: true,
    allowPublicDuringActivePlay: true,
    globalMute: false,
    isActiveSongPhase: false,
    lastRejection: null,
    sending: false,
    initialOpen: false,
    open: undefined,
    hideMobileTrigger: false,
  },
);

const emit = defineEmits<{
  send: [text: string, channel: ChatChannel];
  'clear-public-unread': [];
  'clear-direct-unread': [];
  'clear-rejection': [];
  'visibility-change': [state: { open: boolean; tab: 'public' | 'direct' }];
  'update:open': [value: boolean];
}>();

const internalOpen = shallowRef(props.initialOpen);
const isOpen = computed(() => (props.open !== undefined ? props.open : internalOpen.value));
const activeTab = shallowRef<'public' | 'direct'>('public');
const draftText = shallowRef('');
const listRef = useTemplateRef<HTMLElement>('listRef');
const dialogRef = useTemplateRef<HTMLDialogElement>('dialogRef');
const toggleBtnRef = useTemplateRef<HTMLButtonElement>('toggleBtnRef');
const isMobileViewport = shallowRef(false);

if (typeof window !== 'undefined' && typeof window.matchMedia === 'function') {
  const mq = window.matchMedia(MOBILE_QUERY);
  isMobileViewport.value = mq.matches;
  const onChange = (event: MediaQueryListEvent): void => {
    isMobileViewport.value = event.matches;
  };
  mq.addEventListener('change', onChange);
  onScopeDispose(() => {
    mq.removeEventListener('change', onChange);
  });
}

let activeDialogMode: 'modal' | 'non-modal' | null = null;

watch(
  [isOpen, dialogRef, isMobileViewport],
  ([openState, el, mobile]) => {
    if (!el) {
      activeDialogMode = null;
      return;
    }

    if (!openState) {
      if (el.open && typeof el.close === 'function') {
        el.close();
      }
      activeDialogMode = null;
      return;
    }

    const desiredMode = mobile ? 'modal' : 'non-modal';
    if (el.open && activeDialogMode !== desiredMode && typeof el.close === 'function') {
      el.close();
      activeDialogMode = null;
    }

    if (!el.open) {
      if (mobile && typeof el.showModal === 'function') {
        el.showModal();
        activeDialogMode = 'modal';
      } else if (!mobile && typeof el.show === 'function') {
        el.show();
        activeDialogMode = 'non-modal';
      }
    }
  },
  { immediate: true, flush: 'post' },
);

const totalUnread = computed(() => props.unreadPublicCount + props.unreadDirectCount);

const activeMessages = computed(() =>
  activeTab.value === 'public' ? props.publicMessages : props.directMessages,
);

const publicBlockedReason = computed(() => {
  if (!props.chatEnabled) {
    return 'Chat is currently disabled by the host.';
  }
  if (props.isCallerMuted) {
    return 'You have been muted in chat by the host.';
  }
  if (props.globalMute) {
    return 'Public chat is muted by the host. You can still message the host directly.';
  }
  if (!props.allowPublicDuringActivePlay && props.isActiveSongPhase) {
    return 'Public chat is paused during active songs. You can still message the host directly.';
  }
  return null;
});

const directBlockedReason = computed(() => {
  if (!props.chatEnabled) {
    return 'Chat is currently disabled by the host.';
  }
  if (props.isCallerMuted) {
    return 'You have been muted in chat by the host.';
  }
  return null;
});

const activeBlockedReason = computed(() =>
  activeTab.value === 'public' ? publicBlockedReason.value : directBlockedReason.value,
);

function notifyVisibility(): void {
  emit('visibility-change', { open: isOpen.value, tab: activeTab.value });
  if (!isOpen.value) {
    return;
  }
  if (activeTab.value === 'public') {
    emit('clear-public-unread');
  } else {
    emit('clear-direct-unread');
  }
}

function closeDrawer(): void {
  const wasDesktop = activeDialogMode === 'non-modal';
  const el = dialogRef.value;
  if (el?.open && typeof el.close === 'function') {
    el.close();
  }
  activeDialogMode = null;
  internalOpen.value = false;
  emit('update:open', false);
  notifyVisibility();
  if (wasDesktop) {
    void nextTick(() => toggleBtnRef.value?.focus());
  }
}

function toggleDrawer(): void {
  if (isOpen.value) {
    closeDrawer();
    return;
  }
  internalOpen.value = true;
  emit('update:open', true);
  notifyVisibility();
}

let pressedOutsideDialog = false;

function isOutsideDialogBounds(event: PointerEvent, dialog: HTMLDialogElement): boolean {
  const rect = dialog.getBoundingClientRect();
  return (
    event.clientX < rect.left ||
    event.clientX > rect.right ||
    event.clientY < rect.top ||
    event.clientY > rect.bottom
  );
}

function handleDialogPointerDown(event: PointerEvent): void {
  const el = dialogRef.value;
  pressedOutsideDialog = Boolean(isMobileViewport.value && el && isOutsideDialogBounds(event, el));
}

function handleDialogPointerUp(event: PointerEvent): void {
  const el = dialogRef.value;
  if (pressedOutsideDialog && isMobileViewport.value && el && isOutsideDialogBounds(event, el)) {
    closeDrawer();
  }
  pressedOutsideDialog = false;
}

watch(
  () => props.open,
  (val) => {
    if (val !== undefined) {
      notifyVisibility();
    }
  },
);

function selectTab(tab: 'public' | 'direct'): void {
  activeTab.value = tab;
  emit('clear-rejection');
  notifyVisibility();
}

function handleChatTabKeydown(event: KeyboardEvent): void {
  handleTablistKeydown(event, CHAT_TABS, activeTab.value, selectTab);
}

function handleSubmit(): void {
  const trimmed = draftText.value.trim();
  if (!trimmed || props.sending || activeBlockedReason.value) {
    return;
  }
  const channel = activeTab.value === 'public' ? ChatChannel.Public : ChatChannel.DirectToHost;
  emit('send', trimmed, channel);
  draftText.value = '';
}

function formatTime(iso: string): string {
  const parsed = Date.parse(iso);
  if (Number.isNaN(parsed)) {
    return '';
  }
  return new Date(parsed).toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' });
}

watch(
  () => activeMessages.value.length,
  async () => {
    if (!isOpen.value) {
      return;
    }
    await nextTick();
    if (listRef.value) {
      listRef.value.scrollTop = listRef.value.scrollHeight;
    }
  },
);
</script>

<template>
  <div class="fixed bottom-0 right-0 m-0 md:m-3 z-50">
    <dialog
      v-if="isOpen"
      ref="dialogRef"
      class="ms-card ms-chat-dialog border-white/20 p-3 shadow-2xl"
      aria-label="Room chat drawer"
      data-testid="player-chat-drawer"
      @cancel.prevent="closeDrawer"
      @pointerdown="handleDialogPointerDown"
      @pointerup="handleDialogPointerUp"
    >
      <div class="flex flex-col gap-2">
        <div class="flex justify-between items-center gap-2">
          <div
            class="inline-flex items-stretch"
            role="tablist"
            aria-label="Chat channels"
            @keydown="handleChatTabKeydown"
          >
            <button
              type="button"
              role="tab"
              class="ms-btn ms-btn-sm rounded-r-none"
              :class="activeTab === 'public' ? 'ms-btn-accent' : 'ms-btn-ghost'"
              :aria-selected="activeTab === 'public'"
              :tabindex="activeTab === 'public' ? 0 : -1"
              data-testid="player-chat-tab-public"
              @click="selectTab('public')"
            >
              <span>Room Chat</span>
              <span
                v-if="unreadPublicCount > 0"
                class="ms-badge ms-badge-danger ml-1"
                data-testid="player-chat-unread-public"
              >
                {{ unreadPublicCount }}
              </span>
            </button>
            <button
              type="button"
              role="tab"
              class="ms-btn ms-btn-sm rounded-l-none"
              :class="activeTab === 'direct' ? 'bg-info text-canvas border-info' : 'ms-btn-ghost'"
              :aria-selected="activeTab === 'direct'"
              :tabindex="activeTab === 'direct' ? 0 : -1"
              data-testid="player-chat-tab-direct"
              @click="selectTab('direct')"
            >
              <span>Message Host</span>
              <span
                v-if="unreadDirectCount > 0"
                class="ms-badge ms-badge-danger ml-1"
                data-testid="player-chat-unread-direct"
              >
                {{ unreadDirectCount }}
              </span>
            </button>
          </div>
          <button
            type="button"
            class="ms-btn ms-btn-sm ms-btn-ghost ms-touch-target p-0"
            aria-label="Close chat drawer"
            @click="closeDrawer"
          >
            <X :size="16" aria-hidden="true" />
          </button>
        </div>

        <p v-if="activeTab === 'direct'" class="text-xs text-ink-muted mb-0">
          Private thread visible only to you and the host.
        </p>

        <div
          ref="listRef"
          class="flex flex-col gap-2 overflow-auto py-1 pr-1"
          style="min-height: 9rem; max-height: 15rem"
          data-testid="player-chat-messages"
        >
          <p v-if="activeMessages.length === 0" class="text-ink-muted text-xs text-center my-auto mb-0">
            {{
              activeTab === 'public'
                ? 'No messages yet. Say hello!'
                : 'Need help or a quick pause? Send a private note to the host.'
            }}
          </p>

          <article
            v-for="msg in activeMessages"
            :key="msg.messageId"
            class="ms-subcard p-2 text-xs"
            :class="msg.isHost ? 'border-accent' : ''"
          >
            <div class="flex justify-between items-center gap-2 mb-1">
              <span class="font-semibold truncate inline-flex items-center gap-1" :class="msg.isHost ? 'text-accent' : 'text-ink'">
                <span class="truncate">{{ msg.senderDisplayName }}</span>
                <span v-if="msg.isHost" class="ms-badge ms-badge-accent">Host</span>
              </span>
              <span class="text-ink-muted shrink-0" style="font-size: 0.72rem">
                {{ formatTime(msg.sentAtUtc) }}
              </span>
            </div>
            <div class="text-ink break-words">{{ msg.text }}</div>
          </article>
        </div>

        <div
          v-if="lastRejection"
          class="ms-alert ms-alert-warning py-1.5 px-2 text-xs mb-0 flex justify-between items-center gap-2"
          role="alert"
          data-testid="player-chat-rejection"
        >
          <span>{{ lastRejection.message }}</span>
          <button
            type="button"
            class="bg-transparent border-0 p-0 text-ink font-bold cursor-pointer"
            aria-label="Dismiss notice"
            @click="emit('clear-rejection')"
          >
            &times;
          </button>
        </div>

        <div v-if="activeBlockedReason" class="text-xs text-accent">
          {{ activeBlockedReason }}
        </div>

        <form class="flex gap-2" @submit.prevent="handleSubmit">
          <input
            v-model="draftText"
            type="text"
            maxlength="240"
            enterkeyhint="send"
            class="ms-input flex-1 min-w-0"
            :placeholder="
              activeTab === 'public'
                ? 'Message the room...'
                : 'Private message to host...'
            "
            :aria-label="
              activeTab === 'public'
                ? 'Public room chat message'
                : 'Direct message to host'
            "
            :disabled="Boolean(activeBlockedReason) || sending"
            data-testid="player-chat-input"
          />
          <button
            type="submit"
            class="ms-btn ms-btn-accent shrink-0 ms-touch-target px-3"
            :disabled="Boolean(activeBlockedReason) || sending || !draftText.trim()"
            data-testid="player-chat-send-btn"
          >
            Send
          </button>
        </form>
      </div>
    </dialog>

    <div class="justify-end" :class="hideMobileTrigger ? 'hidden md:flex' : 'flex'">
      <button
        ref="toggleBtnRef"
        type="button"
        class="ms-btn ms-btn-accent shadow-lg ms-touch-target"
        :aria-expanded="isOpen"
        data-testid="player-chat-toggle-btn"
        @click="toggleDrawer"
      >
        <MessageCircle :size="17" aria-hidden="true" />
        <span>Chat</span>
        <span
          v-if="totalUnread > 0 && !isOpen"
          class="ms-badge ms-badge-danger"
          data-testid="player-chat-unread-badge"
        >
          {{ totalUnread }}
        </span>
      </button>
    </div>
  </div>
</template>

<style scoped>
/* Native <dialog> chat drawer */
.ms-chat-dialog {
  position: fixed;
  inset: auto 1rem 4.75rem auto;
  z-index: 1050;
  width: min(23rem, calc(100% - 2rem));
  max-height: min(26rem, calc(100dvh - 9.5rem));
  margin: 0;
  overflow-y: auto;
  color: var(--color-ink);
}

.ms-chat-dialog:not([open]) {
  display: none;
}

.ms-chat-dialog::backdrop {
  background-color: rgb(0 0 0 / 0.62);
}

@media (max-width: 767.98px) {
  .ms-chat-dialog {
    inset: auto 0 0 0;
    width: 100%;
    max-width: 100%;
    max-height: 75dvh;
    margin: auto 0 0 0;
    border-radius: 1rem 1rem 0 0;
    border-left: 0;
    border-right: 0;
    border-bottom: 0;
    padding-bottom: max(0.75rem, env(safe-area-inset-bottom)) !important;
  }
}
</style>
