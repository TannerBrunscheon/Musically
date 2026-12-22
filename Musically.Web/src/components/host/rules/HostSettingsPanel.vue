<script setup lang="ts">
import { computed, onMounted, shallowRef } from 'vue';
import MatchEventSettingsSection from '@/components/host/setup/MatchEventSettingsSection.vue';
import InfoTooltip from '@/components/shared/InfoTooltip.vue';
import { useOptionalHostSession } from '@/composables/host/hostSessionContext';
import {
  type HostSettingsSavePayload,
  useHostSettingsDraft,
} from '@/composables/host/useHostSettingsDraft';
import {
  type AudioOutputDeviceOption,
  type ChatOptionsDto,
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
const isMatchSettingsLocked = computed(() => resolvedStatus.value !== RoomStatus.Lobby);
const resolvedMatchSettings = computed<MatchEventSettingsDto>({
  get: () => props.matchSettings ?? DEFAULT_MATCH_EVENT_SETTINGS,
  set: (next: MatchEventSettingsDto) => {
    emit('update-match-settings', next);
  },
});
const hasDefaultSpeakerOption = computed(() =>
  resolvedOutputDevices.value.some((device) => device.deviceId === 'default'),
);

async function dispatchSavePayload(payload: HostSettingsSavePayload): Promise<void> {
  if (!session) {
    emit('save-settings', payload);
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
  hasUnsavedChanges,
  dirtyChangeCount,
  discardChanges,
  saveSettings,
});
</script>

<template>
  <div class="d-flex flex-column gap-4 pb-5">
    <!-- Live Audio & Pacing (mutable Lobby through Live Play) -->
    <section class="ms-card p-4" aria-labelledby="settings-live-heading">
      <div class="d-flex justify-content-between align-items-start flex-wrap gap-2 mb-3">
        <div>
          <h2 id="settings-live-heading" class="h5 fw-bold mb-1">
            <i class="bi bi-sliders2 me-2 text-warning"></i>Live Audio &amp; Pacing
          </h2>
          <p class="small text-secondary mb-0">
            Safe to adjust in Lobby or during live gameplay; save changes below when ready.
            Lobby-locked gameplay rules live in the <strong>Game Rules</strong> tab.
          </p>
        </div>
        <span class="badge text-bg-dark border border-secondary px-2 py-1 text-light">
          Audio: {{ resolvedAudioStatus }}
        </span>
      </div>

      <div class="row g-3">
        <!-- Speaker / Audio Output selector -->
        <div class="col-12 col-lg-6">
          <div class="ms-subcard p-3 h-100 d-flex flex-column justify-content-between gap-2">
            <div>
              <div class="d-flex justify-content-between align-items-center mb-1">
                <span class="fw-semibold small text-light">
                  <i class="bi bi-speaker me-1 text-info"></i>Speaker Output Device
                  <InfoTooltip label="Speaker Output Device" text="Chooses which physical speaker or audio output plays room audio on Chromium browsers." />
                </span>
                <span class="small text-secondary text-capitalize">
                  {{ resolvedPlaybackProvider }}
                </span>
              </div>
              <p class="small text-secondary mb-2">
                Route room playback to a specific browser audio output where supported.
              </p>
            </div>

            <div v-if="resolvedCanSelectSpeaker" class="d-flex align-items-center gap-2">
              <select
                aria-label="Speaker output device"
                class="form-select form-select-sm bg-dark text-light border-secondary"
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
                class="btn btn-sm ms-btn-ghost flex-shrink-0"
                title="Refresh audio devices"
                @click="handleRefreshSpeakers"
              >
                <i class="bi bi-arrow-clockwise me-1"></i>Refresh
              </button>
            </div>
            <div v-else class="small text-light">
              <i class="bi bi-volume-up me-1 text-secondary"></i>Managed by OS
              <span v-if="resolvedPlaybackProvider === 'spotify'" class="text-secondary">
                (Spotify Connect routes through your active Spotify device)
              </span>
            </div>
          </div>
        </div>

        <!-- Auto-Advance Summary + Hold Duration -->
        <div class="col-12 col-lg-6">
          <div class="ms-subcard p-3 h-100 d-flex flex-column justify-content-between gap-2">
            <div>
              <div class="form-check form-switch mb-1">
                <input
                  id="settingsAutoAdvance"
                  v-model="draftAutoAdvance"
                  class="form-check-input"
                  type="checkbox"
                  role="switch"
                  :disabled="resolvedBusyAction || isFinished"
                />
                <label class="form-check-label fw-semibold text-light" for="settingsAutoAdvance">
                  Auto-Advance Summary
                  <InfoTooltip label="Auto-Advance Summary" text="Automatically moves to the next song or round after the summary screen finishes holding." />
                </label>
              </div>
              <p class="small text-secondary mb-2">
                Hold summary screens briefly after the Stage leaderboard finishes revealing, then
                advance automatically.
              </p>
            </div>

            <div v-if="draftAutoAdvance">
              <label
                for="settingsSummaryDelay"
                class="small text-secondary d-flex justify-content-between mb-1"
              >
                <span>
                  Summary Hold Duration
                  <InfoTooltip label="Summary Hold Duration" text="How many seconds to stay on the summary screen after the Stage leaderboard finishes revealing before advancing." />
                </span>
                <span class="text-light fw-semibold">{{ draftSummaryDelaySeconds }}s</span>
              </label>
              <input
                id="settingsSummaryDelay"
                type="range"
                :min="MIN_SUMMARY_DURATION_MS / 1000"
                :max="MAX_SUMMARY_DURATION_MS / 1000"
                step="1"
                class="form-range"
                :value="draftSummaryDelaySeconds"
                :disabled="resolvedBusyAction || isFinished"
                @input="handleSummaryDelayInput"
              />
            </div>
            <div v-else class="small text-secondary">
              Manual advance active &mdash; click Next Song / Next Round in Live Console when ready.
            </div>
          </div>
        </div>

        <!-- Stage Leaderboard Reveal Speed -->
        <div class="col-12">
          <div class="ms-subcard p-3">
            <div class="fw-semibold small text-light mb-1">
              <i class="bi bi-display me-1 text-warning"></i>Stage Leaderboard Reveal Speed
              <InfoTooltip label="Stage Leaderboard Reveal Speed" text="Controls how fast rankings animate in from bottom to top on the Stage Display during summaries." />
            </div>
            <p class="small text-secondary mb-2">
              Controls bottom-up reveal cadence on <code>/stage</code> for upcoming summaries.
            </p>
            <div class="d-grid gap-2" style="grid-template-columns: repeat(auto-fit, minmax(11rem, 1fr))">
              <button
                v-for="preset in REVEAL_SPEED_PRESETS"
                :key="preset.intervalMs"
                type="button"
                class="ms-choice-card text-start p-2"
                :class="{ 'ms-choice-card--active': draftRevealIntervalMs === preset.intervalMs }"
                :aria-pressed="draftRevealIntervalMs === preset.intervalMs"
                :disabled="resolvedBusyAction || isFinished"
                @click="draftRevealIntervalMs = preset.intervalMs"
              >
                <span class="d-flex justify-content-between align-items-center gap-1 mb-1">
                  <span class="fw-semibold small">{{ preset.label }}</span>
                  <i
                    class="bi small"
                    :class="
                      draftRevealIntervalMs === preset.intervalMs
                        ? 'bi-check-circle-fill text-warning'
                        : 'bi-circle text-secondary'
                    "
                  ></i>
                </span>
                <span class="text-secondary d-block" style="font-size: 0.72rem">
                  {{ preset.description }}
                </span>
              </button>
            </div>
          </div>
        </div>

        <!-- Room Chat & Direct-to-Host Controls (live-editable mid-game) -->
        <div class="col-12" data-testid="settings-chat-section">
          <div class="ms-subcard p-3">
            <div class="fw-semibold small text-light mb-1">
              <i class="bi bi-chat-dots me-1 text-info"></i>Room Chat &amp; Moderation
            </div>
            <p class="small text-secondary mb-3">
              Public chat automatically screens active-song Title, Artist, and unrevealed Theme Round
              answers regardless of matching strictness. Direct-to-Host stays private to you and the
              sender.
            </p>
            <div class="d-flex flex-column gap-2">
              <div class="form-check form-switch mb-0">
                <input
                  id="settingsChatEnabled"
                  v-model="draftChatEnabled"
                  class="form-check-input"
                  type="checkbox"
                  role="switch"
                  :disabled="resolvedBusyAction || isFinished"
                  data-testid="settings-chat-enabled"
                />
                <label class="form-check-label small fw-semibold text-light" for="settingsChatEnabled">
                  Enable Room Chat &amp; Message Host
                </label>
              </div>
              <div class="form-check form-switch mb-0">
                <input
                  id="settingsChatActivePlay"
                  v-model="draftAllowPublicChatDuringActivePlay"
                  class="form-check-input"
                  type="checkbox"
                  role="switch"
                  :disabled="resolvedBusyAction || isFinished || !draftChatEnabled"
                  data-testid="settings-chat-active-play"
                />
                <label class="form-check-label small fw-semibold text-light" for="settingsChatActivePlay">
                  Allow Public Chat During Active Play
                </label>
              </div>
              <div class="form-check form-switch mb-0">
                <input
                  id="settingsChatGlobalMute"
                  v-model="draftGlobalChatMute"
                  class="form-check-input"
                  type="checkbox"
                  role="switch"
                  :disabled="resolvedBusyAction || isFinished || !draftChatEnabled"
                  data-testid="settings-chat-global-mute"
                />
                <label class="form-check-label small fw-semibold text-light" for="settingsChatGlobalMute">
                  Global Public Chat Mute (keeps Direct-to-Host open)
                </label>
              </div>
            </div>
          </div>
        </div>

        <!-- Match / Event Settings (bottom of Settings panel — editable in Lobby, read-only after Round 1) -->
        <div class="col-12" data-testid="settings-match-event-slot">
          <MatchEventSettingsSection
            v-model="resolvedMatchSettings"
            :locked="isMatchSettingsLocked"
            :disabled="resolvedBusyAction"
            id-prefix="settingsMatch"
          />
        </div>
      </div>
    </section>

    <!-- Floating Bottom-Right Save Bar (visible only when changes are pending) -->
    <div
      v-if="hasUnsavedChanges"
      class="position-fixed bottom-0 end-0 m-3 m-md-4 z-3 ms-card border-warning p-3 shadow-lg d-flex align-items-center gap-3 flex-wrap"
      role="region"
      aria-label="Unsaved settings changes"
    >
      <div class="small">
        <span class="fw-bold text-warning">
          {{ dirtyChangeCount }} unsaved change{{ dirtyChangeCount === 1 ? '' : 's' }}
        </span>
      </div>
      <div class="d-flex align-items-center gap-2">
        <button
          type="button"
          class="btn btn-sm ms-btn-ghost"
          :disabled="resolvedBusyAction"
          @click="discardChanges"
        >
          Discard
        </button>
        <button
          type="button"
          class="btn btn-sm btn-warning fw-bold text-dark px-3"
          :disabled="resolvedBusyAction"
          @click="saveSettings"
        >
          <span v-if="resolvedBusyAction" class="spinner-border spinner-border-sm me-1"></span>
          Save Changes
        </button>
      </div>
    </div>
  </div>
</template>
