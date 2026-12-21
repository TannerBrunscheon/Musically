import { createPinia } from 'pinia';
import { describe, expect, it } from 'vitest';
import { createSSRApp, h } from 'vue';
import { renderToString } from 'vue/server-renderer';
import HostQueueEditorPanel from '@/components/host/queue/HostQueueEditorPanel.vue';
import HostQueueRoundCard from '@/components/host/queue/HostQueueRoundCard.vue';
import type { RoomQueueDto, RoundQueueGroupDto } from '@/types/game';

function makeRound(gameRoundNumber: number, isStarted: boolean, isCompleted = false): RoundQueueGroupDto {
  return {
    gameRoundNumber,
    providerType: 'local',
    externalPlaylistId: null,
    playlistName: `Pack ${gameRoundNumber}`,
    configuredSongsCount: 2,
    effectiveSongsCount: 2,
    isCappedToPlaylist: false,
    isStarted,
    isCompleted,
    remainingPoolTracksCount: 5,
    songs: [
      {
        songNumber: 1,
        trackId: `t-${gameRoundNumber}-1`,
        title: `Song ${gameRoundNumber}.1`,
        artist: 'Artist',
        albumArtUrl: null,
        status: isStarted ? 'playing' : 'upcoming',
      },
    ],
  };
}

describe('Dynamic round controls (#48)', () => {
  it('renders Add Round control in HostQueueEditorPanel when rounds exist', async () => {
    const queue: RoomQueueDto = {
      currentGameRoundNumber: 1,
      currentSongNumber: 1,
      rounds: [makeRound(1, true), makeRound(2, false)],
    };

    const app = createSSRApp({
      render: () => h(HostQueueEditorPanel, { queue }),
    });
    app.use(createPinia());
    const html = await renderToString(app);
    expect(html).toContain('data-testid="toggle-add-round"');
    expect(html).toContain('Add Round');
    expect(html).toContain('data-testid="round-theme-gear-1"');
    expect(html).toContain('data-testid="round-theme-gear-2"');
  });

  it('hides Remove Round when canRemoveRound is false', async () => {
    const app = createSSRApp({
      render: () =>
        h(HostQueueRoundCard, {
          round: makeRound(1, false),
          busy: false,
          spotifyConnected: false,
          spotifyPlaylists: [],
          activePicker: null,
          pickerQuery: '',
          pickerResults: [],
          pickerLoading: false,
          canRemoveRound: false,
          isSlotLocked: () => false,
          isDropTarget: () => false,
        }),
    });
    const html = await renderToString(app);
    expect(html).not.toContain('data-testid="remove-round-1"');
  });
});
