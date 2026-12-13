<script setup lang="ts">
import { computed, onMounted, shallowRef } from 'vue';
import { useOptionalHostSession } from '@/composables/host/hostSessionContext';
import {
  type HostSettingsSavePayload,
  useHostSettingsDraft,
} from '@/composables/host/useHostSettingsDraft';
import {
  type AudioOutputDeviceOption,
  type HostAudioStatus,
  type MusicProviderType,
  RoomStatus,
  ScoringMode,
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
  scoringMode?: ScoringMode;
  endSongEarlyEnabled?: boolean;
  autoAdvanceEnabled?: boolean;
  summaryDelaySeconds?: number;
  scoreboardRevealIntervalMs?: number;
  playbackProvider?: MusicProviderType;
  audioStatus?: HostAudioStatus;
  canSelectSpeaker?: boolean;
  outputDevices?: AudioOutputDeviceOption[];
  selectedOutputDeviceId?: string;
}>();

const emit = defineEmits<{
  'save-settings': [payload: HostSettingsSavePayload];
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
const resolvedScoringMode = computed(() =>
  session ? session.live.scoringMode.value : (props.scoringMode ?? ScoringMode.Absolute),
);
const resolvedEndSongEarly = computed(() =>
  session ? session.options.endSongEarlyEnabled.value : (props.endSongEarlyEnabled ?? true),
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

const isFinished = computed(() => resolvedStatus.value === RoomStatus.Finished);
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
    scoringMode: () => resolvedScoringMode.value,
    endSongEarlyEnabled: () => resolvedEndSongEarly.value,
    autoAdvanceEnabled: () => resolvedAutoAdvance.value,
    summaryDelaySeconds: () => resolvedSummaryDelaySeconds.value,
    scoreboardRevealIntervalMs: () => resolvedRevealIntervalMs.value,
    canSelectSpeaker: () => resolvedCanSelectSpeaker.value,
    selectedOutputDeviceId: () => resolvedSelectedOutputDeviceId.value,
  },
  (payload) => {
    void dispatchSavePayload(payload);
  },
);

const {
  isLobby,
  draftSpeakerDeviceId,
  draftEndSongEarly,
  draftAutoAdvance,
  draftSummaryDelaySeconds,
  draftRevealIntervalMs,
  draftScoringMode,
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
  draftEndSongEarly,
  draftAutoAdvance,
  draftSummaryDelaySeconds,
  draftRevealIntervalMs,
  draftScoringMode,
  hasUnsavedChanges,
  dirtyChangeCount,
  discardChanges,
  saveSettings,
});
</script>

<template>
  <div class="d-flex flex-column gap-4 pb-5">
    <!-- Section 1: Live Audio & Pacing (mutable Lobby through Live Play) -->
    <section class="ms-card p-4" aria-labelledby="settings-live-heading">
      <div class="d-flex justify-content-between align-items-start flex-wrap gap-2 mb-3">
        <div>
          <h2 id="settings-live-heading" class="h5 fw-bold mb-1">
            <i class="bi bi-sliders2 me-2 text-warning"></i>Live Audio &amp; Pacing
          </h2>
          <p class="small text-secondary mb-0">
            Safe to adjust in Lobby or during live gameplay; save changes below when ready.
          </p>
        </div>
        <span class="badge text-bg-dark border border-secondary px-2 py-1 text-light">
          Audio: {{ resolvedAudioStatus }}
        </span>
      </div>

      <div class="row g-3">
        <!-- Relocated Speaker / Audio Output selector -->
        <div class="col-12 col-lg-6">
          <div class="ms-subcard p-3 h-100 d-flex flex-column justify-content-between gap-2">
            <div>
              <div class="d-flex justify-content-between align-items-center mb-1">
                <span class="fw-semibold small text-light">
                  <i class="bi bi-speaker me-1 text-info"></i>Speaker Output Device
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

        <!-- End Song Early When All Solved -->
        <div class="col-12 col-lg-6">
          <div class="ms-subcard p-3 h-100 d-flex flex-column justify-content-between gap-2">
            <div class="form-check form-switch mb-0">
              <input
                id="settingsEndSongEarly"
                v-model="draftEndSongEarly"
                class="form-check-input"
                type="checkbox"
                role="switch"
                :disabled="resolvedBusyAction || isFinished"
              />
              <label class="form-check-label fw-semibold text-light" for="settingsEndSongEarly">
                End Song Early When All Solved
              </label>
            </div>
            <p class="small text-secondary mb-0">
              Automatically complete the active song as soon as every connected player solves both
              title and artist. Turning this on mid-song finishes immediately if everyone is done.
            </p>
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
                <span>Summary Hold Duration</span>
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
        <div class="col-12 col-lg-6">
          <div class="ms-subcard p-3 h-100">
            <div class="fw-semibold small text-light mb-1">
              <i class="bi bi-display me-1 text-warning"></i>Stage Leaderboard Reveal Speed
            </div>
            <p class="small text-secondary mb-2">
              Controls bottom-up reveal cadence on <code>/stage</code> for upcoming summaries.
            </p>
            <div class="d-grid gap-2" style="grid-template-columns: repeat(2, minmax(0, 1fr))">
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
      </div>
    </section>

    <!-- Section 2: Game Rules (Lobby Only) -->
    <section class="ms-card p-4" aria-labelledby="settings-rules-heading">
      <div class="d-flex justify-content-between align-items-center flex-wrap gap-2 mb-3">
        <div>
          <h2 id="settings-rules-heading" class="h5 fw-bold mb-1">
            <i class="bi bi-shield-lock me-2 text-info"></i>Game Rules
          </h2>
          <p class="small text-secondary mb-0">
            Scoring rules apply room-wide and can only be changed before Round 1 begins.
          </p>
        </div>
        <span
          class="badge px-2 py-1"
          :class="
            isLobby
              ? 'bg-success bg-opacity-25 text-light border border-success'
              : 'bg-secondary bg-opacity-25 text-light border border-secondary'
          "
        >
          <i class="bi me-1" :class="isLobby ? 'bi-unlock-fill text-success' : 'bi-lock-fill'"></i>
          {{ isLobby ? 'Editable in Lobby' : 'Locked once Round 1 begins' }}
        </span>
      </div>

      <div class="row g-2" :class="{ 'opacity-50': !isLobby }">
        <div class="col-12 col-md-6">
          <button
            type="button"
            class="ms-choice-card w-100 h-100 text-start"
            :class="{ 'ms-choice-card--active': draftScoringMode === ScoringMode.Absolute }"
            :aria-pressed="draftScoringMode === ScoringMode.Absolute"
            :disabled="!isLobby || resolvedBusyAction"
            @click="draftScoringMode = ScoringMode.Absolute"
          >
            <span class="d-flex justify-content-between align-items-center gap-2 mb-1">
              <span class="fw-semibold">Absolute Points</span>
              <i
                class="bi"
                :class="
                  draftScoringMode === ScoringMode.Absolute
                    ? 'bi-check-circle-fill text-warning'
                    : 'bi-circle text-secondary'
                "
              ></i>
            </span>
            <span class="small text-secondary d-block">
              Speed-weighted title + artist scoring fixed against the song timer.
            </span>
          </button>
        </div>
        <div class="col-12 col-md-6">
          <button
            type="button"
            class="ms-choice-card w-100 h-100 text-start"
            :class="{ 'ms-choice-card--active': draftScoringMode === ScoringMode.Relative }"
            :aria-pressed="draftScoringMode === ScoringMode.Relative"
            :disabled="!isLobby || resolvedBusyAction"
            @click="draftScoringMode = ScoringMode.Relative"
          >
            <span class="d-flex justify-content-between align-items-center gap-2 mb-1">
              <span class="fw-semibold">Relative Placement</span>
              <i
                class="bi"
                :class="
                  draftScoringMode === ScoringMode.Relative
                    ? 'bi-check-circle-fill text-warning'
                    : 'bi-circle text-secondary'
                "
              ></i>
            </span>
            <span class="small text-secondary d-block">
              Placement points ranked directly against fellow room players per song.
            </span>
          </button>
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
