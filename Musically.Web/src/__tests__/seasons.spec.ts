import { describe, expect, it } from 'vitest';
import { createSSRApp, h } from 'vue';
import { renderToString } from 'vue/server-renderer';
import LeagueSeasonHistoryTab from '@/components/leagues/LeagueSeasonHistoryTab.vue';
import { SeasonRosterCarryOver, SeasonScoringMode, SeasonStatus, SeasonTiebreaker } from '@/types/seasons';

describe('LeagueSeasonHistoryTab SSR', () => {
  it('renders empty state when no archived seasons exist', async () => {
    const app = createSSRApp({
      render: () =>
        h(LeagueSeasonHistoryTab, {
          slug: 'test-league',
          seasons: [],
        }),
    });

    const html = await renderToString(app);
    expect(html).toContain('No archived seasons yet');
  });

  it('renders archived season card with Season Champion badge', async () => {
    const app = createSSRApp({
      render: () =>
        h(LeagueSeasonHistoryTab, {
          slug: 'test-league',
          seasons: [
            {
              seasonId: '11111111-1111-1111-1111-111111111111',
              leagueId: '22222222-2222-2222-2222-222222222222',
              seasonNumber: 1,
              name: 'Fall 2026',
              status: SeasonStatus.Archived,
              rules: {
                scoringMode: SeasonScoringMode.NightlyPlacementPoints,
                placementPoints: [10, 7, 5],
                beyondTablePoints: 0,
                dropLowestWeeks: 1,
                tiebreakers: [SeasonTiebreaker.MatchWins],
                defaultRosterCarryOver: SeasonRosterCarryOver.CarryOver,
              },
              rulesLocked: true,
              rulesLockedAtUtc: '2026-10-01T00:00:00Z',
              startsAtUtc: null,
              endsAtUtc: null,
              targetWeeks: 8,
              createdAtUtc: '2026-09-20T00:00:00Z',
              activatedAtUtc: '2026-10-01T00:00:00Z',
              archivedAtUtc: '2026-11-30T00:00:00Z',
              countedMatches: 8,
              rosterCount: 4,
              champions: [
                {
                  seasonId: '11111111-1111-1111-1111-111111111111',
                  leagueId: '22222222-2222-2222-2222-222222222222',
                  seasonNumber: 1,
                  seasonName: 'Fall 2026',
                  entityType: 0,
                  entityId: '33333333-3333-3333-3333-333333333333',
                  entityName: 'Trivia Titans',
                  finalPoints: 62,
                  awardedAtUtc: '2026-11-30T00:00:00Z',
                  memberUserIds: ['33333333-3333-3333-3333-333333333333'],
                },
              ],
            },
          ],
        }),
    });

    const html = await renderToString(app);
    expect(html).toContain('Season 1 — Fall 2026');
    expect(html).toContain('Nightly Placement Points');
    expect(html).toContain('Drop lowest 1');
    expect(html).toContain('Season Champion');
    expect(html).toContain('Trivia Titans');
  });
});
