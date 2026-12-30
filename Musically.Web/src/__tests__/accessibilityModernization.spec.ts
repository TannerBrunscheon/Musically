import { describe, expect, it } from 'vitest';
import { createSSRApp } from 'vue';
import { renderToString } from 'vue/server-renderer';
import ChunkedLeaderboardReveal from '@/components/ChunkedLeaderboardReveal.vue';
import PlayerPlayingPanel from '@/components/player/PlayerPlayingPanel.vue';
import PlayerRaffleDrawer from '@/components/player/PlayerRaffleDrawer.vue';
import InfoTooltip from '@/components/shared/InfoTooltip.vue';
import { resolveRouteDocumentTitle } from '@/router';
import { type PlayerSummaryDto, RaffleTicketStatus, RoomStatus } from '@/types/game';
import { getNextTabIndex } from '@/utils/tablistKeys';

function makePlayers(count: number): PlayerSummaryDto[] {
  return Array.from({ length: count }, (_, idx) => ({
    playerId: `p-${idx + 1}`,
    displayName: `Player ${idx + 1}`,
    totalScore: 1000 - idx * 10,
    lastSongPoints: 100,
    roundsSolved: 1,
    hasSolvedCurrentSong: false,
    isActive: true,
    isTeam: false,
    teamMembers: [],
  }));
}

describe('accessibility and platform modernization (#168)', () => {
  it('resolves descriptive per-route document titles', () => {
    expect(resolveRouteDocumentTitle({ name: 'home', params: {}, meta: { title: 'Home' } })).toBe(
      'Musically — Real-Time Musical Trivia',
    );
    expect(
      resolveRouteDocumentTitle({ name: 'host', params: {}, meta: { title: 'Host Console' } }),
    ).toBe('Host Console | Musically');
    expect(
      resolveRouteDocumentTitle({
        name: 'host',
        params: { roomCode: 'abcd' },
        meta: { title: 'Host Console' },
      }),
    ).toBe('Host Room ABCD | Musically');
    expect(
      resolveRouteDocumentTitle({
        name: 'play',
        params: { roomCode: 'xy12' },
        meta: { title: 'Play' },
      }),
    ).toBe('Room XY12 | Musically');
    expect(
      resolveRouteDocumentTitle({ name: 'play', params: {}, meta: { title: 'Play' } }),
    ).toBe('Play | Musically');
    expect(
      resolveRouteDocumentTitle({
        name: 'stage',
        params: { roomCode: 'tv99' },
        meta: { title: 'Stage Display' },
      }),
    ).toBe('Stage Room TV99 | Musically');
    expect(
      resolveRouteDocumentTitle({
        name: 'replay',
        params: { roomCode: 'rp01' },
        meta: { title: 'Game Replay' },
      }),
    ).toBe('Replay RP01 | Musically');
    expect(
      resolveRouteDocumentTitle({ name: 'leagues', params: {}, meta: { title: 'Leagues' } }),
    ).toBe('Leagues | Musically');
    expect(
      resolveRouteDocumentTitle({ name: 'profile', params: {}, meta: { title: 'Profile' } }),
    ).toBe('Profile | Musically');
  });

  it('wraps ArrowLeft, ArrowRight, Home, and End navigation in tablists', () => {
    expect(getNextTabIndex(0, 4, 'ArrowRight')).toBe(1);
    expect(getNextTabIndex(3, 4, 'ArrowRight')).toBe(0);
    expect(getNextTabIndex(0, 4, 'ArrowLeft')).toBe(3);
    expect(getNextTabIndex(2, 4, 'ArrowLeft')).toBe(1);
    expect(getNextTabIndex(2, 4, 'Home')).toBe(0);
    expect(getNextTabIndex(1, 4, 'End')).toBe(3);
    expect(getNextTabIndex(1, 4, 'Enter')).toBeNull();
    expect(getNextTabIndex(0, 0, 'ArrowRight')).toBeNull();
  });

  it('renders InfoTooltip as a native button toggletip with popover="hint", show action, aria-expanded, and no duplicate title', async () => {
    const app = createSSRApp(InfoTooltip, {
      label: 'Scoring Mode',
      text: 'Choose how round scores roll up.',
    });

    const html = await renderToString(app);
    expect(html).toContain('<button');
    expect(html).toContain('type="button"');
    expect(html).toContain('popovertarget=');
    expect(html).toContain('popovertargetaction="show"');
    expect(html).toContain('aria-expanded="false"');
    expect(html).toContain('popover="hint"');
    expect(html).toContain('role="tooltip"');
    expect(html).toContain('Choose how round scores roll up.');
    expect(html).not.toContain('tabindex="0"');
    expect(html).not.toContain(' title=');
  });

  it('renders PlayerRaffleDrawer with native details/summary', async () => {
    const app = createSSRApp(PlayerRaffleDrawer, {
      tickets: [
        {
          ticketNumber: 7,
          reasonLabel: 'Song Win',
          status: RaffleTicketStatus.Active,
        },
      ],
      activeDraw: null,
    });

    const html = await renderToString(app);
    expect(html).toContain('<details');
    expect(html).toContain('<summary');
    expect(html).toContain('data-testid="player-raffle-pill"');
    expect(html).toContain('1 Ticket');
  });

  it('shows Pause/Play toggle in ChunkedLeaderboardReveal only while paginating without conflicting aria-pressed', async () => {
    const paginatingApp = createSSRApp(ChunkedLeaderboardReveal, {
      players: makePlayers(12),
      immediate: true,
      autoPaginateAfterComplete: true,
      pageSize: 5,
    });
    const paginatingHtml = await renderToString(paginatingApp);
    expect(paginatingHtml).toContain('data-testid="leaderboard-pagination-toggle"');
    expect(paginatingHtml).not.toContain('aria-pressed=');
    expect(paginatingHtml).toContain('Pause');

    const staticApp = createSSRApp(ChunkedLeaderboardReveal, {
      players: makePlayers(3),
      immediate: true,
      autoPaginateAfterComplete: true,
      pageSize: 5,
    });
    const staticHtml = await renderToString(staticApp);
    expect(staticHtml).not.toContain('data-testid="leaderboard-pagination-toggle"');
  });

  it('renders PlayerPlayingPanel song timer with native progress element', async () => {
    const app = createSSRApp(PlayerPlayingPanel, {
      joinedRoomCode: 'ABCD',
      currentRoundId: 'r1',
      playerSessionId: 's1',
      status: RoomStatus.Playing,
      timeRemainingMs: 30000,
      progressPercent: 50,
      currentTitleMask: 'H___O',
      currentArtistMask: 'W___D',
      hasSolvedTitle: false,
      hasSolvedArtist: false,
      hasSolvedCurrentSong: false,
      personalOutcome: null,
    });

    const html = await renderToString(app);
    expect(html).toContain('<progress');
    expect(html).toContain('aria-label="Song progress"');
    expect(html).toContain('value="50"');
    expect(html).toContain('max="100"');
  });
});
