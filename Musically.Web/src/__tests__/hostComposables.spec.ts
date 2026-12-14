import { afterEach, describe, expect, it, vi } from 'vitest';
import { computed, createSSRApp, defineComponent, effectScope, h, shallowRef } from 'vue';
import { renderToString } from 'vue/server-renderer';
import type { RouteLocationNormalizedLoaded } from 'vue-router';
import {
  type HostSessionContext,
  injectHostSession,
  provideHostSession,
  useOptionalHostSession,
} from '@/composables/host/hostSessionContext';
import { useHostRoomOptions } from '@/composables/host/useHostRoomOptions';
import { useHostSettingsDraft } from '@/composables/host/useHostSettingsDraft';
import { useHostSummary } from '@/composables/host/useHostSummary';
import { useHostTransport } from '@/composables/host/useHostTransport';
import { useHostModeration } from '@/composables/useHostModeration';
import { computeWithinRoundUpcomingOrder, useHostQueue } from '@/composables/useHostQueue';
import { useRoomLiveState } from '@/composables/useRoomLiveState';
import { useStageDisplay } from '@/composables/useStageDisplay';
import { gameHubClient } from '@/services/gameHubClient';
import { RevealTarget, type RoomQueueDto, RoomStatus, ScoringMode } from '@/types/game';

describe('host & room composables', () => {
  afterEach(() => {
    vi.restoreAllMocks();
  });

  it('computes within-round upcoming track order while ignoring locked slots and completed rounds', () => {
    const sampleQueue: RoomQueueDto = {
      roomCode: 'QUE1',
      currentGameRoundNumber: 1,
      currentSongNumber: 1,
      rounds: [
        {
          gameRoundNumber: 1,
          providerType: 'local',
          externalPlaylistId: null,
          playlistName: 'Built-in Demo Pack',
          configuredSongsCount: 3,
          effectiveSongsCount: 3,
          isCappedToPlaylist: false,
          isStarted: true,
          isCompleted: false,
          remainingPoolTracksCount: 3,
          songs: [
            {
              songNumber: 1,
              trackId: 't1',
              cleanTitle: 'One',
              artistName: 'A1',
              albumArtUrl: null,
              status: 'playing',
            },
            {
              songNumber: 2,
              trackId: 't2',
              cleanTitle: 'Two',
              artistName: 'A2',
              albumArtUrl: null,
              status: 'upcoming',
            },
            {
              songNumber: 3,
              trackId: 't3',
              cleanTitle: 'Three',
              artistName: 'A3',
              albumArtUrl: null,
              status: 'upcoming',
            },
          ],
        },
        {
          gameRoundNumber: 2,
          providerType: 'local',
          externalPlaylistId: null,
          playlistName: 'Built-in Demo Pack',
          configuredSongsCount: 1,
          effectiveSongsCount: 1,
          isCappedToPlaylist: false,
          isStarted: true,
          isCompleted: true,
          remainingPoolTracksCount: 0,
          songs: [
            {
              songNumber: 1,
              trackId: 't4',
              cleanTitle: 'Four',
              artistName: 'A4',
              albumArtUrl: null,
              status: 'played',
            },
          ],
        },
      ],
    };

    expect(computeWithinRoundUpcomingOrder(sampleQueue, 1, 1, 2)).toBeNull();
    expect(computeWithinRoundUpcomingOrder(sampleQueue, 1, 2, 3)).toEqual(['t3', 't2']);
    expect(computeWithinRoundUpcomingOrder(sampleQueue, 2, 1, 1)).toBeNull();

    const roomCode = shallowRef<string | null>('QUE1');
    const queueComposable = useHostQueue({ roomCode, requireHostToken: () => 'host-tok' });
    queueComposable.applyQueueUpdate(sampleQueue);
    expect(queueComposable.upcomingSongCount.value).toBe(2);
    queueComposable.resetQueue();
    expect(queueComposable.queue.value).toBeNull();
    expect(queueComposable.upcomingSongCount.value).toBe(0);
  });

  it('loads moderation roster, adjusts score, and kicks players strictly by public playerId in useHostModeration', async () => {
    const getRosterSpy = vi.spyOn(gameHubClient.moderation, 'getModerationRoster').mockResolvedValue({
      roomCode: 'MOD1',
      currentGameRoundNumber: 2,
      scoringMode: ScoringMode.Relative,
      totalCount: 1,
      page: 1,
      pageSize: 20,
      totalPages: 1,
      players: [
        {
          playerId: 'pub-1',
          displayName: 'AliceMod',
          isRegistered: true,
          isConnected: true,
          currentSongScore: 300,
          currentRoundScore: 800,
          totalScore: 1000,
          hasSolvedTitle: true,
          hasSolvedArtist: false,
          roundScores: { '1': 900, '2': 800 },
        },
      ],
    });
    const adjustSpy = vi.spyOn(gameHubClient.moderation, 'adjustPlayerScore').mockResolvedValue({
      playerId: 'pub-1',
      displayName: 'AliceMod',
      isRegistered: true,
      isConnected: true,
      currentSongScore: 300,
      currentRoundScore: 950,
      totalScore: 1000,
      hasSolvedTitle: true,
      hasSolvedArtist: false,
      roundScores: { '1': 900, '2': 950 },
    });
    const kickSpy = vi.spyOn(gameHubClient.moderation, 'kickPlayer').mockResolvedValue();

    const roomCode = shallowRef<string | null>('MOD1');
    const mod = useHostModeration({ roomCode, requireHostToken: () => 'host-tok' });

    await mod.loadModerationRoster(1, 'alice');
    expect(getRosterSpy).toHaveBeenCalledWith('MOD1', 'host-tok', 'alice', 1, 20);
    expect(mod.moderationRoster.value?.players[0]?.playerId).toBe('pub-1');

    const adjusted = await mod.adjustPlayerScore('pub-1', 2, 150, 'Bonus');
    expect(adjusted).toBe(true);
    expect(adjustSpy).toHaveBeenCalledWith('MOD1', 'host-tok', 'pub-1', 2, 150, 'Bonus');

    const kicked = await mod.kickPlayer('pub-1', null);
    expect(kicked).toBe(true);
    expect(kickSpy).toHaveBeenCalledWith('MOD1', 'host-tok', 'pub-1', null);

    mod.resetModeration();
    expect(mod.moderationRoster.value).toBeNull();
  });

  it('useStageDisplay syncs scoreboardRevealIntervalMs from RoomSyncSnapshotDto and live RoomOptionsUpdated broadcasts', () => {
    let registeredHandlers: Parameters<typeof gameHubClient.setHandlers>[0] | null = null;
    const setHandlersSpy = vi.spyOn(gameHubClient, 'setHandlers').mockImplementation((handlers) => {
      registeredHandlers = handlers;
      return () => {};
    });

    const scope = effectScope();
    try {
      const stage = scope.run(() =>
        useStageDisplay({
          params: { roomCode: 'STG1' },
          query: { dt: 'tok1' },
        } as unknown as RouteLocationNormalizedLoaded),
      )!;

      stage.registerHubListeners();
      expect(stage.scoreboardRevealIntervalMs.value).toBe(1500);

      registeredHandlers?.FullStateSync?.({
        roomCode: 'STG1',
        status: RoomStatus.Playing,
        scoringMode: ScoringMode.Absolute,
        roundNumber: 1,
        totalRounds: 2,
        songsPerRound: 5,
        songNumber: 1,
        effectiveSongsInRound: 5,
        gameRoundNumber: 1,
        currentTitleMask: '____',
        currentArtistMask: '____',
        elapsedMs: 1000,
        durationMs: 60000,
        revealedChars: [],
        topPlayers: [],
        roomOptions: {
          scoringMode: ScoringMode.Absolute,
          endSongEarlyEnabled: true,
          autoAdvanceEnabled: true,
          summaryDurationMs: 10000,
          scoreboardRevealIntervalMs: 0,
        },
      });
      expect(stage.scoreboardRevealIntervalMs.value).toBe(0);

      registeredHandlers?.RoomOptionsUpdated?.({
        scoringMode: ScoringMode.Absolute,
        endSongEarlyEnabled: false,
        autoAdvanceEnabled: true,
        summaryDurationMs: 12000,
        scoreboardRevealIntervalMs: 2000,
      });
      expect(stage.scoreboardRevealIntervalMs.value).toBe(2000);

      registeredHandlers?.RoomOptionsUpdated?.({
        scoringMode: ScoringMode.Absolute,
        endSongEarlyEnabled: false,
        autoAdvanceEnabled: true,
        summaryDurationMs: 12000,
        scoreboardRevealIntervalMs: 9999,
      });
      expect(stage.scoreboardRevealIntervalMs.value).toBe(1500);
    } finally {
      scope.stop();
      setHandlersSpy.mockRestore();
    }
  });

  it('useRoomLiveState folds snapshots, round deltas, character reveals, and resets cleanly', () => {
    const live = useRoomLiveState({ defaultTotalRounds: 3, defaultSongsPerRound: 5 });

    live.applyRoundStarted('r-1', 1, 3, '____', '____', 60000);
    expect(live.status.value).toBe(RoomStatus.Playing);
    expect(live.currentTitleMask.value).toBe('____');

    live.applyRevealCharacters('r-1', [{ index: 0, char: 'M', target: RevealTarget.Title }]);
    live.applyRevealCharacters('wrong-round', [{ index: 0, char: 'X', target: RevealTarget.Title }]);
    expect(live.currentTitleMask.value).toBe('M___');

    expect(live.applyRoundPaused('r-1', 12000)).toBe(true);
    expect(live.status.value).toBe(RoomStatus.Paused);
    expect(live.timeRemainingMs.value).toBe(48000);

    expect(live.applyRoundResumed('r-1', 12000)).toBe(true);
    expect(live.status.value).toBe(RoomStatus.Playing);

    live.resetLiveState();
    expect(live.roomCode.value).toBeNull();
    expect(live.status.value).toBe(RoomStatus.Lobby);
    expect(live.currentTitleMask.value).toBe('');
  });

  it('useHostSettingsDraft tracks dirty flags accurately and omits disabled auto-advance delay deltas', () => {
    const onSave = vi.fn();
    const status = shallowRef<RoomStatus>(RoomStatus.Lobby);
    const autoAdvance = shallowRef(false);
    const scoringMode = shallowRef<ScoringMode>(ScoringMode.Absolute);

    const draft = useHostSettingsDraft(
      {
        status: () => status.value,
        busyAction: () => false,
        scoringMode: () => scoringMode.value,
        endSongEarlyEnabled: () => true,
        autoAdvanceEnabled: () => autoAdvance.value,
        summaryDelaySeconds: () => 10,
        scoreboardRevealIntervalMs: () => 1500,
        canSelectSpeaker: () => false,
        selectedOutputDeviceId: () => 'default',
      },
      onSave,
    );

    expect(draft.hasUnsavedChanges.value).toBe(false);
    draft.draftSummaryDelaySeconds.value = 18;
    expect(draft.summaryDelayDirty.value).toBe(false);

    draft.draftAutoAdvance.value = true;
    draft.draftScoringMode.value = ScoringMode.Relative;
    expect(draft.dirtyChangeCount.value).toBe(3);

    draft.saveSettings();
    expect(onSave).toHaveBeenCalledWith({
      options: {
        scoringMode: ScoringMode.Relative,
        autoAdvanceEnabled: true,
        summaryDurationMs: 18000,
      },
      speakerDeviceId: null,
    });
  });

  it('useHostTransport invokes startNextRound, pausePlayback, and fades before nextSong', async () => {
    const unlockFromGesture = vi.fn().mockResolvedValue(undefined);
    const fadeOutForNextStep = vi.fn().mockResolvedValue(undefined);
    const syncFromPauseEvent = vi.fn();
    const stopSummaryTimer = vi.fn();
    const startSpy = vi.spyOn(gameHubClient.host, 'startNextRound').mockResolvedValue();
    const pauseSpy = vi.spyOn(gameHubClient.host, 'pausePlayback').mockResolvedValue();
    const nextSongSpy = vi.spyOn(gameHubClient.host, 'startNextSong').mockResolvedValue();

    const status = shallowRef<RoomStatus>(RoomStatus.Lobby);
    const roomCode = shallowRef<string | null>('TRN1');
    const roundId = shallowRef<string | null>('r-1');
    const isSummaryStage = shallowRef(false);

    const transport = useHostTransport({
      hub: gameHubClient,
      roomCode,
      status,
      currentRoundId: roundId,
      isSummaryStage,
      requireHostToken: () => 'ht-1',
      setBusyAction: vi.fn(),
      setErrorMessage: vi.fn(),
      setAudioErrorMessage: vi.fn(),
      unlockFromGesture,
      resumePlayback: vi.fn().mockResolvedValue(undefined),
      syncFromPauseEvent,
      fadeOutForNextStep,
      startUiTimer: vi.fn(),
      stopSummaryTimer,
    });

    await transport.handleEnableAudioAndStart();
    expect(unlockFromGesture).toHaveBeenCalledTimes(1);
    expect(startSpy).toHaveBeenCalledWith('TRN1', 'ht-1');

    status.value = RoomStatus.Playing;
    await transport.handlePausePlayback();
    expect(pauseSpy).toHaveBeenCalledWith('TRN1', 'ht-1', 'r-1');
    expect(syncFromPauseEvent).toHaveBeenCalledTimes(1);

    status.value = RoomStatus.SongSummary;
    isSummaryStage.value = true;
    await transport.handleNextSong();
    expect(stopSummaryTimer).toHaveBeenCalledTimes(1);
    expect(fadeOutForNextStep).toHaveBeenCalledTimes(1);
    expect(nextSongSpy).toHaveBeenCalledWith('TRN1', 'ht-1');
  });

  it('hostSessionContext enforces provider presence for injectHostSession and allows optional fallback', async () => {
    const OutsideConsumer = defineComponent({
      setup() {
        const optional = useOptionalHostSession();
        let threw = false;
        try {
          injectHostSession();
        } catch {
          threw = true;
        }
        return () => h('div', `${optional === null ? 'none' : 'some'}:${threw ? 'threw' : 'ok'}`);
      },
    });
    expect(await renderToString(createSSRApp(OutsideConsumer))).toContain('none:threw');

    const fakeSession = {
      hub: gameHubClient,
      roomCode: shallowRef('CTX1'),
    } as unknown as HostSessionContext;

    const Provider = defineComponent({
      setup(_, { slots }) {
        provideHostSession(fakeSession);
        return () => h('div', slots.default?.());
      },
    });
    const InsideConsumer = defineComponent({
      setup() {
        const injected = injectHostSession();
        return () => h('span', injected.roomCode.value ?? '');
      },
    });

    const html = await renderToString(
      createSSRApp({ render: () => h(Provider, null, { default: () => h(InsideConsumer) }) }),
    );
    expect(html).toContain('CTX1');
  });

  it('useHostSummary reacts to autoAdvanceEnabled and summaryDurationMs changes without timer callbacks on useHostRoomOptions', async () => {
    vi.useFakeTimers();
    vi.setSystemTime(new Date('2026-12-13T20:00:00Z'));

    const updateSpy = vi.spyOn(gameHubClient.options, 'updateRoomOptions');
    const roomCode = shallowRef<string | null>('SUM1');
    const status = shallowRef<RoomStatus>(RoomStatus.SongSummary);
    const isSummaryStage = computed(
      () => status.value === RoomStatus.SongSummary || status.value === RoomStatus.RoundSummary,
    );
    const scoringMode = shallowRef<ScoringMode>(ScoringMode.Absolute);

    const scope = effectScope();
    try {
      const { roomOptions, summary } = scope.run(() => {
        const roomOptions = useHostRoomOptions({
          hub: gameHubClient,
          roomCode,
          scoringMode,
          requireHostToken: () => 'ht-sum',
          setErrorMessage: vi.fn(),
        });
        const summary = useHostSummary({
          hub: gameHubClient,
          roomCode,
          status,
          isSummaryStage,
          autoAdvanceEnabled: roomOptions.autoAdvanceEnabled,
          summaryDurationMs: roomOptions.summaryDurationMs,
          requireHostToken: () => 'ht-sum',
          setBusyAction: vi.fn(),
          setErrorMessage: vi.fn(),
        });
        return { roomOptions, summary };
      })!;

      // Reveal completes while autoAdvanceEnabled is still false -> countdown stays 0
      summary.applyScoreboardRevealedLocally();
      expect(summary.summaryRemainingMs.value).toBe(0);

      // Remote RoomOptionsUpdated enables autoAdvance (12s) -> countdown starts immediately
      roomOptions.applyRoomOptions({
        scoringMode: ScoringMode.Absolute,
        endSongEarlyEnabled: true,
        autoAdvanceEnabled: true,
        summaryDurationMs: 12000,
        scoreboardRevealIntervalMs: 1500,
      });
      expect(summary.summaryRemainingMs.value).toBe(12000);

      // Advance 3s, then save an unrelated option (endSongEarlyEnabled) -> must NOT reset countdown
      vi.advanceTimersByTime(3000);
      const remainingBeforeUnrelated = summary.summaryRemainingMs.value;
      expect(remainingBeforeUnrelated).toBeLessThan(12000);

      updateSpy.mockResolvedValueOnce({
        scoringMode: ScoringMode.Absolute,
        endSongEarlyEnabled: false,
        autoAdvanceEnabled: true,
        summaryDurationMs: 12000,
        scoreboardRevealIntervalMs: 1500,
      });
      await roomOptions.handleUpdateRoomOptions({ endSongEarlyEnabled: false });
      expect(summary.summaryRemainingMs.value).toBe(remainingBeforeUnrelated);

      // Changing summaryDurationMs live restarts countdown to the new duration
      updateSpy.mockResolvedValueOnce({
        scoringMode: ScoringMode.Absolute,
        endSongEarlyEnabled: false,
        autoAdvanceEnabled: true,
        summaryDurationMs: 18000,
        scoreboardRevealIntervalMs: 1500,
      });
      await roomOptions.handleUpdateRoomOptions({ summaryDurationMs: 18000 });
      expect(summary.summaryRemainingMs.value).toBe(18000);

      // Disabling autoAdvance stops the summary timer (remaining stops decaying)
      updateSpy.mockResolvedValueOnce({
        scoringMode: ScoringMode.Absolute,
        endSongEarlyEnabled: false,
        autoAdvanceEnabled: false,
        summaryDurationMs: 18000,
        scoreboardRevealIntervalMs: 1500,
      });
      await roomOptions.handleUpdateRoomOptions({ autoAdvanceEnabled: false });
      const stoppedAt = summary.summaryRemainingMs.value;
      vi.advanceTimersByTime(3000);
      expect(summary.summaryRemainingMs.value).toBe(stoppedAt);
    } finally {
      scope.stop();
      vi.useRealTimers();
    }
  });
});
