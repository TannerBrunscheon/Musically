import { computed, shallowRef, watch } from 'vue';
import {
  type RoomStatus,
  RoomStatus as RoomStatusValues,
  type ScoringMode,
  type UpdateRoomOptionsInputDto,
} from '@/types/game';
import { MAX_SUMMARY_DURATION_MS, MIN_SUMMARY_DURATION_MS } from '@/utils/maskUtils';

export interface HostSettingsDraftSource {
  status: () => RoomStatus;
  busyAction: () => boolean;
  scoringMode: () => ScoringMode;
  endSongEarlyEnabled: () => boolean;
  autoAdvanceEnabled: () => boolean;
  summaryDelaySeconds: () => number;
  scoreboardRevealIntervalMs: () => number;
  canSelectSpeaker: () => boolean;
  selectedOutputDeviceId: () => string;
}

export interface HostSettingsSavePayload {
  options: UpdateRoomOptionsInputDto | null;
  speakerDeviceId: string | null;
}

/**
 * Tracks editable draft values for HostSettingsPanel, synchronizes unmodified drafts with
 * incoming server snapshots, and builds minimal option/speaker patches on save.
 */
export function useHostSettingsDraft(
  source: HostSettingsDraftSource,
  onSave: (payload: HostSettingsSavePayload) => void,
) {
  const isLobby = computed(() => source.status() === RoomStatusValues.Lobby);
  const isFinished = computed(() => source.status() === RoomStatusValues.Finished);
  const normalizedSelectedSpeakerId = computed(() => source.selectedOutputDeviceId() || 'default');

  const draftSpeakerDeviceId = shallowRef(normalizedSelectedSpeakerId.value);
  const draftEndSongEarly = shallowRef(source.endSongEarlyEnabled());
  const draftAutoAdvance = shallowRef(source.autoAdvanceEnabled());
  const draftSummaryDelaySeconds = shallowRef(source.summaryDelaySeconds());
  const draftRevealIntervalMs = shallowRef(source.scoreboardRevealIntervalMs());
  const draftScoringMode = shallowRef(source.scoringMode());

  function bindCleanPropSync<T>(getter: () => T, draft: { value: T }): void {
    watch(getter, (next, prev) => {
      if (draft.value === prev) {
        draft.value = next;
      }
    });
  }

  bindCleanPropSync(source.scoringMode, draftScoringMode);
  bindCleanPropSync(source.endSongEarlyEnabled, draftEndSongEarly);
  bindCleanPropSync(source.autoAdvanceEnabled, draftAutoAdvance);
  bindCleanPropSync(source.summaryDelaySeconds, draftSummaryDelaySeconds);
  bindCleanPropSync(source.scoreboardRevealIntervalMs, draftRevealIntervalMs);
  bindCleanPropSync(() => normalizedSelectedSpeakerId.value, draftSpeakerDeviceId);

  watch(source.status, () => {
    if (!isLobby.value) {
      draftScoringMode.value = source.scoringMode();
    }
  });

  const speakerDirty = computed(
    () => source.canSelectSpeaker() && draftSpeakerDeviceId.value !== normalizedSelectedSpeakerId.value,
  );
  const scoringModeDirty = computed(
    () => isLobby.value && draftScoringMode.value !== source.scoringMode(),
  );
  const endSongEarlyDirty = computed(
    () => draftEndSongEarly.value !== source.endSongEarlyEnabled(),
  );
  const autoAdvanceDirty = computed(
    () => draftAutoAdvance.value !== source.autoAdvanceEnabled(),
  );
  const summaryDelayDirty = computed(
    () =>
      draftAutoAdvance.value &&
      Number(draftSummaryDelaySeconds.value) !== Number(source.summaryDelaySeconds()),
  );
  const revealIntervalDirty = computed(
    () => draftRevealIntervalMs.value !== source.scoreboardRevealIntervalMs(),
  );

  const dirtyChangeCount = computed(() => {
    const flags = [
      speakerDirty.value,
      scoringModeDirty.value,
      endSongEarlyDirty.value,
      autoAdvanceDirty.value,
      summaryDelayDirty.value,
      revealIntervalDirty.value,
    ];
    return flags.filter(Boolean).length;
  });

  const hasUnsavedChanges = computed(() => !isFinished.value && dirtyChangeCount.value > 0);

  function selectSummaryDelay(seconds: number): void {
    draftSummaryDelaySeconds.value = seconds;
  }

  function handleCustomSummaryInput(event: Event): void {
    const target = event.target as HTMLInputElement | null;
    const parsed = Number(target?.value ?? draftSummaryDelaySeconds.value);
    if (Number.isFinite(parsed)) {
      draftSummaryDelaySeconds.value = parsed;
    }
  }

  function discardChanges(): void {
    draftSpeakerDeviceId.value = normalizedSelectedSpeakerId.value;
    draftEndSongEarly.value = source.endSongEarlyEnabled();
    draftAutoAdvance.value = source.autoAdvanceEnabled();
    draftSummaryDelaySeconds.value = source.summaryDelaySeconds();
    draftRevealIntervalMs.value = source.scoreboardRevealIntervalMs();
    draftScoringMode.value = source.scoringMode();
  }

  function saveSettings(): void {
    if (!hasUnsavedChanges.value || source.busyAction()) {
      return;
    }

    const options: UpdateRoomOptionsInputDto = {};
    let hasOptionPatch = false;

    if (scoringModeDirty.value) {
      options.scoringMode = draftScoringMode.value;
      hasOptionPatch = true;
    }
    if (endSongEarlyDirty.value) {
      options.endSongEarlyEnabled = draftEndSongEarly.value;
      hasOptionPatch = true;
    }
    if (autoAdvanceDirty.value) {
      options.autoAdvanceEnabled = draftAutoAdvance.value;
      hasOptionPatch = true;
    }
    if (summaryDelayDirty.value || (autoAdvanceDirty.value && draftAutoAdvance.value)) {
      const clampedMs = Math.min(
        MAX_SUMMARY_DURATION_MS,
        Math.max(MIN_SUMMARY_DURATION_MS, Math.round(draftSummaryDelaySeconds.value) * 1000),
      );
      options.summaryDurationMs = clampedMs;
      hasOptionPatch = true;
    }
    if (revealIntervalDirty.value) {
      options.scoreboardRevealIntervalMs = draftRevealIntervalMs.value;
      hasOptionPatch = true;
    }

    onSave({
      options: hasOptionPatch ? options : null,
      speakerDeviceId: speakerDirty.value ? draftSpeakerDeviceId.value : null,
    });
  }

  return {
    isLobby,
    draftSpeakerDeviceId,
    draftEndSongEarly,
    draftAutoAdvance,
    draftSummaryDelaySeconds,
    draftRevealIntervalMs,
    draftScoringMode,
    speakerDirty,
    scoringModeDirty,
    endSongEarlyDirty,
    autoAdvanceDirty,
    summaryDelayDirty,
    revealIntervalDirty,
    dirtyChangeCount,
    hasUnsavedChanges,
    selectSummaryDelay,
    handleCustomSummaryInput,
    discardChanges,
    saveSettings,
  };
}
