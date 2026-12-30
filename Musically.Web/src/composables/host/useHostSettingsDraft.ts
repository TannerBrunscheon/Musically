import { computed, shallowRef, watch } from 'vue';
import {
  type ChatOptionsDto,
  DEFAULT_CHAT_OPTIONS,
  type RoomStatus,
  RoomStatus as RoomStatusValues,
  type UpdateRoomOptionsInputDto,
} from '@/types/game';
import { MAX_SUMMARY_DURATION_MS, MIN_SUMMARY_DURATION_MS } from '@/utils/maskUtils';

export interface HostSettingsDraftSource {
  status: () => RoomStatus;
  busyAction: () => boolean;
  autoAdvanceEnabled: () => boolean;
  summaryDelaySeconds: () => number;
  scoreboardRevealIntervalMs: () => number;
  canSelectSpeaker: () => boolean;
  selectedOutputDeviceId: () => string;
  chatOptions?: () => ChatOptionsDto;
  isTeamsMode?: () => boolean;
  showTeamMembersOnStage?: () => boolean;
}

export interface HostSettingsSavePayload {
  options: UpdateRoomOptionsInputDto | null;
  speakerDeviceId: string | null;
  showTeamMembersOnStage?: boolean;
}

/**
 * Tracks editable live AV/pacing draft values for HostSettingsPanel, synchronizes unmodified
 * drafts with incoming server snapshots, and builds minimal patches on save.
 * Lobby-locked gameplay rules live in `HostGameRulesPanel.vue`.
 */
export function useHostSettingsDraft(
  source: HostSettingsDraftSource,
  onSave: (payload: HostSettingsSavePayload) => void,
) {
  const isLobby = computed(() => source.status() === RoomStatusValues.Lobby);
  const isFinished = computed(() => source.status() === RoomStatusValues.Finished);
  const normalizedSelectedSpeakerId = computed(() => source.selectedOutputDeviceId() || 'default');

  const resolvedChatSource = () => source.chatOptions?.() ?? DEFAULT_CHAT_OPTIONS;
  const draftSpeakerDeviceId = shallowRef(normalizedSelectedSpeakerId.value);
  const draftAutoAdvance = shallowRef(source.autoAdvanceEnabled());
  const draftSummaryDelaySeconds = shallowRef(source.summaryDelaySeconds());
  const draftRevealIntervalMs = shallowRef(source.scoreboardRevealIntervalMs());
  const draftChatEnabled = shallowRef(resolvedChatSource().enabled);
  const draftAllowPublicChatDuringActivePlay = shallowRef(resolvedChatSource().allowPublicChatDuringActivePlay);
  const draftGlobalChatMute = shallowRef(resolvedChatSource().globalMute);
  const draftShowTeamMembersOnStage = shallowRef(source.showTeamMembersOnStage?.() ?? true);

  function bindCleanPropSync<T>(getter: () => T, draft: { value: T }): void {
    watch(getter, (next, prev) => {
      if (draft.value === prev) {
        draft.value = next;
      }
    });
  }

  bindCleanPropSync(source.autoAdvanceEnabled, draftAutoAdvance);
  bindCleanPropSync(source.summaryDelaySeconds, draftSummaryDelaySeconds);
  bindCleanPropSync(source.scoreboardRevealIntervalMs, draftRevealIntervalMs);
  bindCleanPropSync(() => normalizedSelectedSpeakerId.value, draftSpeakerDeviceId);
  bindCleanPropSync(() => resolvedChatSource().enabled, draftChatEnabled);
  bindCleanPropSync(() => resolvedChatSource().allowPublicChatDuringActivePlay, draftAllowPublicChatDuringActivePlay);
  bindCleanPropSync(() => resolvedChatSource().globalMute, draftGlobalChatMute);
  bindCleanPropSync(() => source.showTeamMembersOnStage?.() ?? true, draftShowTeamMembersOnStage);

  const speakerDirty = computed(
    () => source.canSelectSpeaker() && draftSpeakerDeviceId.value !== normalizedSelectedSpeakerId.value,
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
  const chatDirty = computed(() => {
    const current = resolvedChatSource();
    return (
      draftChatEnabled.value !== current.enabled ||
      draftAllowPublicChatDuringActivePlay.value !== current.allowPublicChatDuringActivePlay ||
      draftGlobalChatMute.value !== current.globalMute
    );
  });
  const showTeamMembersDirty = computed(
    () =>
      (source.isTeamsMode?.() ?? false) &&
      draftShowTeamMembersOnStage.value !== (source.showTeamMembersOnStage?.() ?? true),
  );

  const dirtyChangeCount = computed(() => {
    const flags = [
      speakerDirty.value,
      autoAdvanceDirty.value,
      summaryDelayDirty.value,
      revealIntervalDirty.value,
      chatDirty.value,
      showTeamMembersDirty.value,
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
    draftAutoAdvance.value = source.autoAdvanceEnabled();
    draftSummaryDelaySeconds.value = source.summaryDelaySeconds();
    draftRevealIntervalMs.value = source.scoreboardRevealIntervalMs();
    const currentChat = resolvedChatSource();
    draftChatEnabled.value = currentChat.enabled;
    draftAllowPublicChatDuringActivePlay.value = currentChat.allowPublicChatDuringActivePlay;
    draftGlobalChatMute.value = currentChat.globalMute;
    draftShowTeamMembersOnStage.value = source.showTeamMembersOnStage?.() ?? true;
  }

  function saveSettings(): void {
    if (!hasUnsavedChanges.value || source.busyAction()) {
      return;
    }

    const options: UpdateRoomOptionsInputDto = {};
    let hasOptionPatch = false;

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
    if (chatDirty.value) {
      options.chat = {
        enabled: draftChatEnabled.value,
        allowPublicChatDuringActivePlay: draftAllowPublicChatDuringActivePlay.value,
        globalMute: draftGlobalChatMute.value,
      };
      hasOptionPatch = true;
    }

    onSave({
      options: hasOptionPatch ? options : null,
      speakerDeviceId: speakerDirty.value ? draftSpeakerDeviceId.value : null,
      showTeamMembersOnStage: showTeamMembersDirty.value ? draftShowTeamMembersOnStage.value : undefined,
    });
  }

  return {
    isLobby,
    draftSpeakerDeviceId,
    draftAutoAdvance,
    draftSummaryDelaySeconds,
    draftRevealIntervalMs,
    draftChatEnabled,
    draftAllowPublicChatDuringActivePlay,
    draftGlobalChatMute,
    draftShowTeamMembersOnStage,
    speakerDirty,
    autoAdvanceDirty,
    summaryDelayDirty,
    revealIntervalDirty,
    chatDirty,
    showTeamMembersDirty,
    dirtyChangeCount,
    hasUnsavedChanges,
    selectSummaryDelay,
    handleCustomSummaryInput,
    discardChanges,
    saveSettings,
  };
}
