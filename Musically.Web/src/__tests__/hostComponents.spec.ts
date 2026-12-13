import { createPinia, setActivePinia } from 'pinia';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { type ComponentInternalInstance, createSSRApp, h } from 'vue';
import { renderToString } from 'vue/server-renderer';
import { MemoryStorage } from '@/__tests__/helpers/memoryStorage';
import { renderViewWithExposed } from '@/__tests__/helpers/ssrRenderHelpers';
import HostAdminMonitorPanel from '@/components/host/HostAdminMonitorPanel.vue';
import HostLobbyPanel from '@/components/host/HostLobbyPanel.vue';
import HostModerationPanel from '@/components/host/HostModerationPanel.vue';
import HostQueueEditorPanel from '@/components/host/HostQueueEditorPanel.vue';
import HostSettingsPanel from '@/components/host/HostSettingsPanel.vue';
import { RoomStatus, ScoringMode } from '@/types/game';
import PlayerView from '@/views/PlayerView.vue';

describe('Host panel components SSR rendering', () => {
  beforeEach(() => {
    setActivePinia(createPinia());
    vi.stubGlobal('localStorage', new MemoryStorage());
    vi.stubGlobal('sessionStorage', new MemoryStorage());
  });

  afterEach(() => {
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
  });

  it('renders host-perspective letter tiles with revealed and ghosted hidden characters in HostAdminMonitorPanel', async () => {
    const app = createSSRApp({
      render: () =>
        h(HostAdminMonitorPanel, {
          status: RoomStatus.Playing,
          gameRoundNumber: 1,
          roundNumber: 1,
          totalRounds: 3,
          songNumber: 1,
          effectiveSongsInRound: 5,
          hasMoreSongsInRound: true,
          isFinalRound: false,
          timeRemainingMs: 42000,
          progressPercent: 30,
          currentTitleMask: '___rl_g__ B_ul_v__d',
          currentArtistMask: '_ch_ V_l__y',
          audioStatus: 'playing',
          hostActiveSong: {
            gameRoundNumber: 1,
            songNumber: 1,
            cleanTitle: 'Starlight Boulevard',
            artistName: 'Echo Valley',
            albumArtUrl: null,
            providerType: 'local',
          },
          liveSolveFeed: [],
          roundSummary: null,
          primaryBoardTitle: 'Song Results',
          secondaryBoardTitle: 'Round Standings',
          primaryBoardPlayers: [],
          secondaryBoardPlayers: [],
          topPlayers: [],
          summaryRemainingMs: 0,
          busyAction: false,
          autoAdvanceEnabled: true,
          summaryDelaySeconds: 10,
        }),
    });

    const html = await renderToString(app);
    expect(html).toContain('Visible on Stage &amp; Player Screens');
    expect(html).toContain('ms-host-hint-tile--revealed');
    expect(html).toContain('ms-host-hint-tile--hidden');
    expect(html).toContain('8/18');
    expect(html).toContain('5/10');
    expect(html).not.toContain('___rl_g__');
    expect(html).not.toContain('id="adminAutoAdvance"');
    expect(html).toContain('Auto-Advance on (10s hold)');
  });

  it('renders HostQueueEditorPanel grouped by round with locked indicators, upcoming controls, and unstarted-round playlist select', async () => {
    const app = createSSRApp({
      render: () =>
        h(HostQueueEditorPanel, {
          queue: {
            roomCode: 'QUE2',
            currentGameRoundNumber: 1,
            currentSongNumber: 1,
            rounds: [
              {
                gameRoundNumber: 1,
                providerType: 'local',
                externalPlaylistId: null,
                playlistName: 'Built-in Demo Pack',
                configuredSongsCount: 2,
                effectiveSongsCount: 2,
                isCappedToPlaylist: false,
                isStarted: true,
                isCompleted: false,
                remainingPoolTracksCount: 3,
                songs: [
                  {
                    songNumber: 1,
                    trackId: 't-1',
                    cleanTitle: 'Active Song',
                    artistName: 'Live Band',
                    albumArtUrl: null,
                    status: 'playing',
                  },
                  {
                    songNumber: 2,
                    trackId: 't-2',
                    cleanTitle: 'Next Up Track',
                    artistName: 'Future Artist',
                    albumArtUrl: null,
                    status: 'upcoming',
                  },
                ],
              },
              {
                gameRoundNumber: 2,
                providerType: 'spotify',
                externalPlaylistId: 'pl-90s',
                playlistName: '90s Throwbacks',
                configuredSongsCount: 1,
                effectiveSongsCount: 1,
                isCappedToPlaylist: false,
                isStarted: false,
                isCompleted: false,
                remainingPoolTracksCount: 0,
                songs: [
                  {
                    songNumber: 1,
                    trackId: 't-3',
                    cleanTitle: 'Nineties Classic',
                    artistName: 'Retro Crew',
                    albumArtUrl: null,
                    status: 'upcoming',
                  },
                ],
              },
            ],
          },
          loading: false,
          busy: false,
          errorMessage: null,
          spotifyConnected: true,
          spotifyPlaylists: [
            { id: 'pl-90s', name: '90s Throwbacks', trackCount: 40 },
            { id: 'pl-rock', name: 'Classic Rock', trackCount: 80 },
          ],
          searchRoundTracks: async () => [],
        }),
    });

    const html = await renderToString(app);
    expect(html).toContain('Upcoming Song Queue');
    expect(html).toContain('Round 1');
    expect(html).toContain('Round 2');
    expect(html).toContain('Now Playing');
    expect(html).toContain('Active Song');
    expect(html).toContain('Next Up Track');
    expect(html).toContain('Swap');
    expect(html).toContain('Remove song 2 from Round 1');
    expect(html).toContain('bi-trash3');
    expect(html).toContain('Each round must keep at least 1 song');
    expect(html).toContain('id="queue-count-r1"');
    expect(html).toContain('Shuffle songs in Round 1');
    expect(html).toContain('+ Add Song to Round 1');
    expect(html).toContain('All songs from this playlist are already in this round.');
    expect(html).not.toContain('id="queue-playlist-r1"');
    expect(html).toContain('id="queue-playlist-r2"');
    expect(html).toContain('Classic Rock (80)');
  });

  it('renders HostModerationPanel with scores, solve status, moderation controls, and PlayerView kicked notice', async () => {
    const modApp = createSSRApp({
      render: () =>
        h(HostModerationPanel, {
          roster: {
            roomCode: 'MOD2',
            currentGameRoundNumber: 2,
            scoringMode: ScoringMode.Relative,
            totalCount: 2,
            page: 1,
            pageSize: 20,
            totalPages: 1,
            players: [
              {
                playerId: 'pub-alice',
                displayName: 'AliceLive',
                isRegistered: true,
                isConnected: true,
                currentSongScore: 450,
                currentRoundScore: 900,
                totalScore: 1850,
                hasSolvedTitle: true,
                hasSolvedArtist: true,
                roundScores: { '1': 800, '2': 900 },
              },
              {
                playerId: 'pub-bob',
                displayName: 'BobGuest',
                isRegistered: false,
                isConnected: false,
                currentSongScore: 0,
                currentRoundScore: 200,
                totalScore: 400,
                hasSolvedTitle: false,
                hasSolvedArtist: false,
                roundScores: { '1': 400, '2': 200 },
              },
            ],
          },
          status: RoomStatus.Playing,
          loading: false,
          busy: false,
          errorMessage: null,
          searchQuery: '',
        }),
    });

    const modHtml = await renderToString(modApp);
    expect(modHtml).toContain('Players &amp; Live Moderation');
    expect(modHtml).toContain('AliceLive');
    expect(modHtml).toContain('Title + Artist solved');
    expect(modHtml).toContain('1,850');
    expect(modHtml).toContain('BobGuest');
    expect(modHtml).toContain('Offline');
    expect(modHtml).toContain('Adjust Score');
    expect(modHtml).toContain('Kick AliceLive');
    expect(modHtml).not.toContain('playerSessionId');
    expect(modHtml).not.toContain('Points amount');
    expect(modHtml).not.toContain('Subtract points from AliceLive');
    expect(modHtml).not.toContain('Add points to AliceLive');

    const openModApp = createSSRApp({
      render: () =>
        h(HostModerationPanel, {
          roster: {
            roomCode: 'MOD2',
            currentGameRoundNumber: 2,
            scoringMode: ScoringMode.Relative,
            totalCount: 1,
            page: 1,
            pageSize: 20,
            totalPages: 1,
            players: [
              {
                playerId: 'pub-alice',
                displayName: 'AliceLive',
                isRegistered: true,
                isConnected: true,
                currentSongScore: 450,
                currentRoundScore: 900,
                totalScore: 1850,
                hasSolvedTitle: true,
                hasSolvedArtist: true,
                roundScores: { '1': 800, '2': 900 },
              },
            ],
          },
          status: RoomStatus.Playing,
          loading: false,
          busy: false,
          errorMessage: null,
          searchQuery: '',
        }),
    });
    openModApp.mixin({
      created(this: { $: ComponentInternalInstance }) {
        const setupState = this.$.setupState as Record<string, unknown> | undefined;
        if (setupState && 'editingPlayerId' in setupState) {
          setupState.editingPlayerId = 'pub-alice';
        }
      },
    });
    const openModHtml = await renderToString(openModApp);
    expect(openModHtml).toContain('adj-round-pub-alice');
    expect(openModHtml).toContain('Round 1 (800 pts)');
    expect(openModHtml).toContain('Round 2 (900 pts)');
    expect(openModHtml).toContain('Points amount');
    expect(openModHtml).toContain('value="100"');
    expect(openModHtml).toContain('step="1"');
    expect(openModHtml).not.toContain('step="50"');
    expect(openModHtml).toContain('Subtract points from AliceLive');
    expect(openModHtml).toContain('Add points to AliceLive');
    expect(openModHtml).not.toContain('Reason (optional)');
    expect(openModHtml).not.toContain('Apply Adjustment');

    const { html: kickedHtml } = await renderViewWithExposed<{
      kickedMessage: { value: string | null };
    }>(PlayerView, '/play/MOD2', (exposed) => {
      exposed.kickedMessage.value = 'Removed from room';
    });
    expect(kickedHtml).toContain('Removed from room');
    expect(kickedHtml).toContain('Join Another Room');
  });

  it('renders HostSettingsPanel with preselected ms-choice-card--active states, auto-populated speaker default, dark-mode Lobby badge, and floating bottom-right Save bar on draft edit', async () => {
    const lobbySettingsApp = createSSRApp({
      render: () =>
        h(HostSettingsPanel, {
          status: RoomStatus.Lobby,
          busyAction: false,
          scoringMode: ScoringMode.Relative,
          endSongEarlyEnabled: true,
          autoAdvanceEnabled: true,
          summaryDelaySeconds: 12,
          scoreboardRevealIntervalMs: 0,
          playbackProvider: 'local',
          audioStatus: 'idle',
          canSelectSpeaker: true,
          outputDevices: [],
          selectedOutputDeviceId: 'default',
        }),
    });

    const lobbyHtml = await renderToString(lobbySettingsApp);
    expect(lobbyHtml).toContain('Live Audio &amp; Pacing');
    expect(lobbyHtml).toContain('System Default Speaker');
    expect(lobbyHtml).toContain('End Song Early When All Solved');
    expect(lobbyHtml).toContain('Auto-Advance Summary');
    expect(lobbyHtml).toContain('Stage Leaderboard Reveal Speed');
    expect(lobbyHtml).toContain('Instant');
    expect(lobbyHtml).toContain('Dramatic (2s)');
    expect(lobbyHtml).toContain('ms-choice-card--active');
    expect(lobbyHtml).toContain('Game Rules');
    expect(lobbyHtml).toContain('Editable in Lobby');
    expect(lobbyHtml).not.toContain('text-success-emphasis');
    expect(lobbyHtml).not.toContain('Per-Round Setup');
    expect(lobbyHtml).not.toContain('Save Changes');

    const dirtySettingsApp = createSSRApp({
      render: () =>
        h(HostSettingsPanel, {
          status: RoomStatus.Lobby,
          busyAction: false,
          scoringMode: ScoringMode.Absolute,
          endSongEarlyEnabled: true,
          autoAdvanceEnabled: false,
          summaryDelaySeconds: 10,
          scoreboardRevealIntervalMs: 1500,
          playbackProvider: 'local',
          audioStatus: 'idle',
          canSelectSpeaker: true,
          outputDevices: [{ deviceId: 'hdmi-1', label: 'Living Room TV' }],
          selectedOutputDeviceId: 'hdmi-1',
        }),
    });
    dirtySettingsApp.mixin({
      created(this: { $: ComponentInternalInstance }) {
        const exposed = this.$.exposed as unknown as {
          draftScoringMode?: { value: ScoringMode };
          draftRevealIntervalMs?: { value: number };
        };
        if (exposed?.draftScoringMode && exposed?.draftRevealIntervalMs) {
          exposed.draftScoringMode.value = ScoringMode.Relative;
          exposed.draftRevealIntervalMs.value = 2000;
        }
      },
    });
    const dirtyHtml = await renderToString(dirtySettingsApp);
    expect(dirtyHtml).toContain('position-fixed bottom-0 end-0');
    expect(dirtyHtml).toContain('2 unsaved changes');
    expect(dirtyHtml).toContain('Discard');
    expect(dirtyHtml).toContain('Save Changes');

    const liveSettingsApp = createSSRApp({
      render: () =>
        h(HostSettingsPanel, {
          status: RoomStatus.Playing,
          busyAction: false,
          scoringMode: ScoringMode.Absolute,
          endSongEarlyEnabled: false,
          autoAdvanceEnabled: false,
          summaryDelaySeconds: 10,
          scoreboardRevealIntervalMs: 1500,
          playbackProvider: 'spotify',
          audioStatus: 'playing',
          canSelectSpeaker: false,
          outputDevices: [],
          selectedOutputDeviceId: 'default',
        }),
    });

    const liveHtml = await renderToString(liveSettingsApp);
    expect(liveHtml).toContain('Locked once Round 1 begins');
    expect(liveHtml).toContain('Managed by OS');
    expect(liveHtml).toContain('Manual advance active');

    const lobbyPanelHtml = await renderToString(
      createSSRApp({
        render: () =>
          h(HostLobbyPanel, {
            roomCode: 'SET1',
            joinUrl: 'http://localhost:5173/play/SET1',
            busyAction: false,
            players: [],
            activePlayerCount: 0,
            page: 1,
            totalPages: 1,
            pageSize: 10,
          }),
      }),
    );
    expect(lobbyPanelHtml).not.toContain('id="lobbyAutoAdvance"');
    expect(lobbyPanelHtml).toContain('Settings');
  });
});
