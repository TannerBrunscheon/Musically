<script setup lang="ts">
import {
  CheckCircle2,
  Circle,
  MessageSquare,
  Monitor,
  RefreshCw,
  SlidersHorizontal,
  Speaker,
  Users,
  Volume2,
} from '@lucide/vue';
import { computed, onMounted, shallowRef } from 'vue';
import InfoTooltip from '@/components/shared/InfoTooltip.vue';
import UnsavedChangesBar from '@/components/shared/UnsavedChangesBar.vue';
import { useOptionalHostSession } from '@/composables/host/hostSessionContext';
import {
  type HostSettingsSavePayload,
  useHostSettingsDraft,
} from '@/composables/host/useHostSettingsDraft';
import {
  type AudioOutputDeviceOption,
  type ChatOptionsDto,
  CompetitionFormat,
  DEFAULT_CHAT_OPTIONS,
  DEFAULT_MATCH_EVENT_SETTINGS,
  type HostAudioStatus,
  type MatchEventSettingsDto,
  type MusicProviderType,
  RoomStatus,
} from '@/types/game';
import {
  DEFAULT_SUMMARY_DURATION_MS,
  MAX_SUMMARY_DURATION_MS,
  MIN_SUMMARY_DURATION_MS,
} from '@/utils/maskUtils';
import { DEFAULT_REVEAL_INTERVAL_MS, REVEAL_SPEED_PRESETS } from '@/utils/scoreboardReveal';

export type { HostSettingsSavePayload };

const props = defineProps<{
  status?: RoomStatus;
  busyAction?: boolean;
  autoAdvanceEnabled?: boolean;
  summaryDelaySeconds?: number;
  scoreboardRevealIntervalMs?: number;
  playbackProvider?: MusicProviderType;
  audioStatus?: HostAudioStatus;
  canSelectSpeaker?: boolean;
  outputDevices?: AudioOutputDeviceOption[];
  selectedOutputDeviceId?: string;
  matchSettings?: MatchEventSettingsDto | null;
  chatOptions?: ChatOptionsDto | null;
}>();

const emit = defineEmits<{
  'save-settings': [payload: HostSettingsSavePayload];
  'update-match-settings': [payload: MatchEventSettingsDto];
  'refresh-speakers': [];
}>();

const session = useOptionalHostSession();
const savingSettings = shallowRef(false);

const resolvedStatus = computed(() =>
  session ? session.live.status.value : (props.status ?? RoomStatus.Lobby),
);
const resolvedBusyAction = computed(() =>
  session
    ? session.ui.busyAction.value || savingSettings.value
    : Boolean(props.busyAction) || savingSettings.value,
);
const resolvedAutoAdvance = computed(() =>
  session ? session.options.autoAdvanceEnabled.value : Boolean(props.autoAdvanceEnabled),
);
const resolvedSummaryDelaySeconds = computed(() =>
  session
    ? session.options.summaryDelaySeconds.value
    : (props.summaryDelaySeconds ?? DEFAULT_SUMMARY_DURATION_MS / 1000),
);
const resolvedRevealIntervalMs = computed(() =>
  session
    ? session.options.scoreboardRevealIntervalMs.value
    : (props.scoreboardRevealIntervalMs ?? DEFAULT_REVEAL_INTERVAL_MS),
);
const resolvedPlaybackProvider = computed(() =>
  session ? session.audio.playbackProvider.value : (props.playbackProvider ?? 'local'),
);
const resolvedAudioStatus = computed(() =>
  session ? session.audio.audioStatus.value : (props.audioStatus ?? 'idle'),
);
const resolvedCanSelectSpeaker = computed(() =>
  session ? session.audio.canSelectSpeaker.value : Boolean(props.canSelectSpeaker),
);
const resolvedOutputDevices = computed(() =>
  session ? session.audio.outputDevices.value : (props.outputDevices ?? []),
);
const resolvedSelectedOutputDeviceId = computed(() =>
  session ? session.audio.selectedOutputDeviceId.value : (props.selectedOutputDeviceId ?? 'default'),
);
const resolvedChatOptions = computed<ChatOptionsDto>(() =>
  session
    ? (session.options.roomOptions.value.chat ?? DEFAULT_CHAT_OPTIONS)
    : (props.chatOptions ?? DEFAULT_CHAT_OPTIONS),
);

const isFinished = computed(() => resolvedStatus.value === RoomStatus.Finished);
const resolvedMatchSettings = computed<MatchEventSettingsDto>(
  () => props.matchSettings ?? DEFAULT_MATCH_EVENT_SETTINGS,
);
const isTeamsMode = computed(
  () => resolvedMatchSettings.value.competitionFormat === CompetitionFormat.Teams,
);
const hasDefaultSpeakerOption = computed(() =>
  resolvedOutputDevices.value.some((device) => device.deviceId === 'default'),
);

async function dispatchSavePayload(payload: HostSettingsSavePayload): Promise<void> {
  if (payload.showTeamMembersOnStage !== undefined) {
    emit('update-match-settings', {
      ...resolvedMatchSettings.value,
      showTeamMembersOnStage: payload.showTeamMembersOnStage,
    });
  }

  if (!session) {
    if (payload.options || payload.speakerDeviceId) {
      emit('save-settings', payload);
    }
    return;
  }

  if (!payload.options && !payload.speakerDeviceId) {
    return;
  }

  savingSettings.value = true;
  try {
    if (payload.speakerDeviceId) {
      await session.audio.setSpeakerDevice(payload.speakerDeviceId);
    }
    if (payload.options) {
      await session.options.updateRoomOptions(payload.options);
    }
  } finally {
    savingSettings.value = false;
  }
}

const draft = useHostSettingsDraft(
  {
    status: () => resolvedStatus.value,
    busyAction: () => resolvedBusyAction.value,
    autoAdvanceEnabled: () => resolvedAutoAdvance.value,
    summaryDelaySeconds: () => resolvedSummaryDelaySeconds.value,
    scoreboardRevealIntervalMs: () => resolvedRevealIntervalMs.value,
    canSelectSpeaker: () => resolvedCanSelectSpeaker.value,
    selectedOutputDeviceId: () => resolvedSelectedOutputDeviceId.value,
    chatOptions: () => resolvedChatOptions.value,
    isTeamsMode: () => isTeamsMode.value,
    showTeamMembersOnStage: () => resolvedMatchSettings.value.showTeamMembersOnStage,
  },
  (payload) => {
    void dispatchSavePayload(payload);
  },
);

const {
  draftSpeakerDeviceId,
  draftAutoAdvance,
  draftSummaryDelaySeconds,
  draftRevealIntervalMs,
  draftChatEnabled,
  draftAllowPublicChatDuringActivePlay,
  draftGlobalChatMute,
  draftShowTeamMembersOnStage,
  dirtyChangeCount,
  hasUnsavedChanges,
  handleCustomSummaryInput: handleSummaryDelayInput,
  discardChanges,
  saveSettings,
} = draft;

function handleSpeakerDraftChange(event: Event): void {
  const target = event.target as HTMLSelectElement | null;
  draftSpeakerDeviceId.value = target?.value || 'default';
}

function handleRefreshSpeakers(): void {
  if (session) {
    void session.audio.refreshOutputDevices();
    return;
  }
  emit('refresh-speakers');
}

onMounted(() => {
  if (session) {
    void session.audio.refreshOutputDevices();
  }
});

defineExpose({
  draftSpeakerDeviceId,
  draftAutoAdvance,
  draftSummaryDelaySeconds,
  draftRevealIntervalMs,
  draftChatEnabled,
  draftAllowPublicChatDuringActivePlay,
  draftGlobalChatMute,
  draftShowTeamMembersOnStage,
  hasUnsavedChanges,
  dirtyChangeCount,
  discardChanges,
  saveSettings,
});
</script>

<template>
  <div class="flex flex-col gap-4 pb-6">
    <!-- Live Audio & Pacing (mutable Lobby through Live Play) -->
    <section class="ms-card p-4" aria-labelledby="settings-live-heading">
      <div class="flex justify-between items-start flex-wrap gap-2 mb-3">
        <div>
          <h2 id="settings-live-heading" class="text-lg font-bold mb-1 inline-flex items-center gap-2">
            <SlidersHorizontal :size="18" class="text-accent shrink-0" aria-hidden="true" />
            <span>Show Controls</span>
          </h2>
          <p class="text-xs text-ink-muted mb-0">
            Live controls that never lock &mdash; adjust anytime during Lobby or gameplay and save
            changes below. Locked rules live in the <strong class="text-ink">Game Rules</strong>
            tab.
          </p>
        </div>
        <span class="ms-badge bg-canvas border border-white/15 text-ink px-2 py-1">
          Audio: {{ resolvedAudioStatus }}
        </span>
      </div>

      <div class="grid grid-cols-1 lg:grid-cols-2 gap-3">
        <!-- Speaker / Audio Output selector -->
        <div class="ms-subcard p-3 h-full flex flex-col justify-between gap-2">
          <div>
            <div class="flex justify-between items-center mb-1">
              <span class="font-semibold text-xs text-ink inline-flex items-center gap-1">
                <Speaker :size="14" class="text-info shrink-0" aria-hidden="true" />
                <span>Speaker Output Device</span>
                <InfoTooltip label="Speaker Output Device" text="Chooses which physical speaker or audio output plays room audio on Chromium browsers." />
              </span>
              <span class="text-xs text-ink-muted capitalize">
                {{ resolvedPlaybackProvider }}
              </span>
            </div>
            <p class="text-xs text-ink-muted mb-2">
              Route room playback to a specific browser audio output where supported.
            </p>
          </div>

          <div v-if="resolvedCanSelectSpeaker" class="flex items-center gap-2">
            <select
              aria-label="Speaker output device"
              class="ms-select ms-select-sm flex-1 min-w-0"
              :value="draftSpeakerDeviceId"
              :disabled="resolvedBusyAction"
              @change="handleSpeakerDraftChange"
            >
              <option v-if="!hasDefaultSpeakerOption" value="default">
                System Default Speaker
              </option>
              <option
                v-for="device in resolvedOutputDevices"
                :key="device.deviceId"
                :value="device.deviceId"
              >
                {{ device.label }}
              </option>
            </select>
            <button
              type="button"
              class="ms-btn ms-btn-sm ms-btn-ghost shrink-0"
              title="Refresh audio devices"
              @click="handleRefreshSpeakers"
            >
              <RefreshCw :size="13" aria-hidden="true" />
              <span>Refresh</span>
            </button>
          </div>
          <div v-else class="text-xs text-ink inline-flex items-center gap-1.5 flex-wrap">
            <Volume2 :size="13" class="text-ink-muted shrink-0" aria-hidden="true" />
            <span>Managed by OS</span>
            <span v-if="resolvedPlaybackProvider === 'spotify'" class="text-ink-muted">
              (Spotify Connect routes through your active Spotify device)
            </span>
          </div>
        </div>

        <!-- Auto-Advance Summary + Hold Duration -->
        <div class="ms-subcard p-3 h-full flex flex-col justify-between gap-2">
          <div>
            <div class="inline-flex items-center gap-1 mb-1">
              <label class="inline-flex items-center gap-2 font-semibold text-sm text-ink cursor-pointer" for="settingsAutoAdvance">
                <input
                  id="settingsAutoAdvance"
                  v-model="draftAutoAdvance"
                  class="ms-switch"
                  type="checkbox"
                  switch
                  role="switch"
                  :disabled="resolvedBusyAction || isFinished"
                />
                <span>Auto-Advance Summary</span>
              </label>
              <InfoTooltip label="Auto-Advance Summary" text="Automatically moves to the next song or round after the summary screen finishes holding." />
            </div>
            <p class="text-xs text-ink-muted mb-2">
              Hold summary screens briefly after the Stage leaderboard finishes revealing, then
              advance automatically.
            </p>
          </div>

          <div v-if="draftAutoAdvance">
            <div class="text-xs text-ink-muted flex justify-between items-center mb-1">
              <span class="inline-flex items-center">
                <label for="settingsSummaryDelay">Summary Hold Duration</label>
                <InfoTooltip label="Summary Hold Duration" text="How many seconds to stay on the summary screen after the Stage leaderboard finishes revealing before advancing." />
              </span>
              <span class="text-ink font-semibold">{{ draftSummaryDelaySeconds }}s</span>
            </div>
            <input
              id="settingsSummaryDelay"
              type="range"
              :min="MIN_SUMMARY_DURATION_MS / 1000"
              :max="MAX_SUMMARY_DURATION_MS / 1000"
              step="1"
              class="w-full accent-accent"
              :value="draftSummaryDelaySeconds"
              :disabled="resolvedBusyAction || isFinished"
              @input="handleSummaryDelayInput"
            />
          </div>
          <div v-else class="text-xs text-ink-muted">
            Manual advance active &mdash; click Next Song / Next Round in Live Console when ready.
          </div>
        </div>

        <!-- Stage Leaderboard Reveal Speed -->
        <div class="lg:col-span-2 ms-subcard p-3">
          <div class="font-semibold text-xs text-ink mb-1 inline-flex items-center gap-1">
            <Monitor :size="14" class="text-accent shrink-0" aria-hidden="true" />
            <span>Stage Leaderboard Reveal Speed</span>
            <InfoTooltip label="Stage Leaderboard Reveal Speed" text="Controls how fast rankings animate in from bottom to top on the Stage Display during summaries." />
          </div>
          <p class="text-xs text-ink-muted mb-2">
            Controls how fast rankings reveal on the Stage Display.
          </p>
          <div class="grid gap-2 grid-cols-[repeat(auto-fit,minmax(11rem,1fr))]">
            <button
              v-for="preset in REVEAL_SPEED_PRESETS"
              :key="preset.intervalMs"
              type="button"
              class="ms-choice-card text-left p-2"
              :class="{ 'ms-choice-card--active': draftRevealIntervalMs === preset.intervalMs }"
              :aria-pressed="draftRevealIntervalMs === preset.intervalMs"
              :disabled="resolvedBusyAction || isFinished"
              @click="draftRevealIntervalMs = preset.intervalMs"
            >
              <span class="flex justify-between items-center gap-1 mb-1">
                <span class="font-semibold text-xs">{{ preset.label }}</span>
                <CheckCircle2 v-if="draftRevealIntervalMs === preset.intervalMs" :size="14" class="text-accent shrink-0" aria-hidden="true" />
                <Circle v-else :size="14" class="text-ink-muted shrink-0" aria-hidden="true" />
              </span>
              <span class="text-ink-muted block text-[0.72rem]">
                {{ preset.description }}
              </span>
            </button>
          </div>
        </div>

        <!-- Room Chat & Direct-to-Host Controls (live-editable mid-game) -->
        <div class="lg:col-span-2 ms-subcard p-3" data-testid="settings-chat-section">
          <div class="font-semibold text-xs text-ink mb-1 inline-flex items-center gap-1">
            <MessageSquare :size="14" class="text-info shrink-0" aria-hidden="true" />
            <span>Room Chat &amp; Moderation</span>
          </div>
          <p class="text-xs text-ink-muted mb-3">
            Public chat automatically screens active-song Title, Artist, and unrevealed Theme Round
            answers regardless of matching strictness. Direct-to-Host stays private to you and the
            sender.
          </p>
          <div class="flex flex-col gap-2">
            <label class="inline-flex items-center gap-2 text-xs font-semibold text-ink cursor-pointer" for="settingsChatEnabled">
              <input
                id="settingsChatEnabled"
                v-model="draftChatEnabled"
                class="ms-switch"
                type="checkbox"
                switch
                role="switch"
                :disabled="resolvedBusyAction || isFinished"
                data-testid="settings-chat-enabled"
              />
              <span>Enable Room Chat &amp; Message Host</span>
            </label>
            <label class="inline-flex items-center gap-2 text-xs font-semibold text-ink cursor-pointer" for="settingsChatActivePlay">
              <input
                id="settingsChatActivePlay"
                v-model="draftAllowPublicChatDuringActivePlay"
                class="ms-switch"
                type="checkbox"
                switch
                role="switch"
                :disabled="resolvedBusyAction || isFinished || !draftChatEnabled"
                data-testid="settings-chat-active-play"
              />
              <span>Allow Public Chat During Active Play</span>
            </label>
            <label class="inline-flex items-center gap-2 text-xs font-semibold text-ink cursor-pointer" for="settingsChatGlobalMute">
              <input
                id="settingsChatGlobalMute"
                v-model="draftGlobalChatMute"
                class="ms-switch"
                type="checkbox"
                switch
                role="switch"
                :disabled="resolvedBusyAction || isFinished || !draftChatEnabled"
                data-testid="settings-chat-global-mute"
              />
              <span>Global Public Chat Mute (keeps Direct-to-Host open)</span>
            </label>
          </div>
        </div>

        <!-- Show Team Members on Stage (live toggle, Teams Mode only) -->
        <div
          v-if="isTeamsMode"
          class="lg:col-span-2 ms-subcard p-3"
          data-testid="show-controls-team-members"
        >
          <div class="font-semibold text-xs text-ink mb-2 inline-flex items-center gap-1">
            <Users :size="14" class="text-accent shrink-0" aria-hidden="true" />
            <span>Teams Display</span>
          </div>
          <div class="inline-flex items-center gap-1">
            <label
              class="inline-flex items-center gap-2 text-xs font-semibold text-ink cursor-pointer"
              for="showControlsTeamMembers"
            >
              <input
                id="showControlsTeamMembers"
                v-model="draftShowTeamMembersOnStage"
                class="ms-switch"
                type="checkbox"
                switch
                role="switch"
                :disabled="resolvedBusyAction || isFinished"
              />
              <span>Show Team Members on Stage</span>
            </label>
            <InfoTooltip
              label="Show Team Members on Stage"
              text="When off, the Stage Display shows only team names and scores without listing individual teammates underneath."
            />
          </div>
        </div>
      </div>
    </section>

    <UnsavedChangesBar
      :change-count="hasUnsavedChanges ? dirtyChangeCount : 0"
      :busy="resolvedBusyAction"
      aria-label="Unsaved show controls changes"
      @discard="discardChanges"
      @save="saveSettings"
    />
  </div>
</template>
