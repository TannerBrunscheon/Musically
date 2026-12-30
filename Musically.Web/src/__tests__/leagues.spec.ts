import { describe, expect, it } from 'vitest';
import { createSSRApp, h } from 'vue';
import { renderToString } from 'vue/server-renderer';
import LeagueHostsSection from '@/components/leagues/LeagueHostsSection.vue';
import LeagueRosterTab from '@/components/leagues/LeagueRosterTab.vue';
import LeagueSettingsForm from '@/components/leagues/LeagueSettingsForm.vue';
import { CompetitionFormat, DEFAULT_THEME_RULES, EndSongEarlyMode, RequiredTargets, RevealOrder, RevealTargetMode, ScoringMode, ShowWordStructure, TypoTolerance } from '@/types/game';
import { DEFAULT_LEAGUE_SETTINGS, LeagueMemberRole, LeagueTeamRole } from '@/types/leagues';

describe('Weekly Leagues Slice 1 components (#67)', () => {
  it('renders LeagueSettingsForm with InfoTooltips and League Auto-Enroll toggle', async () => {
    const app = createSSRApp({
      render: () =>
        h(LeagueSettingsForm, {
          leagueName: 'Taproom Tuesday Trivia',
          modelValue: { ...DEFAULT_LEAGUE_SETTINGS },
        }),
    });

    const html = await renderToString(app);
    expect(html).toContain('League Settings');
    expect(html).toContain('League Auto-Enroll');
    expect(html).toContain('Regular Badge Rules');
    expect(html).toContain('ms-info-tip');
    expect(html).toContain('lucide-info');
    expect(html).not.toContain('bi-info-circle');
    expect(html).toContain('Show Badge on Stage');
  });

  it('renders LeagueHostsSection with invite link generator, exact lookup, and role badges', async () => {
    const app = createSSRApp({
      render: () =>
        h(LeagueHostsSection, {
          slug: 'taproom-tuesday',
          ownerUserId: 'owner-1',
          members: [
            {
              userId: 'owner-1',
              displayName: 'Alice',
              role: LeagueMemberRole.Admin,
              joinedAtUtc: '2026-12-21T00:00:00Z',
            },
            {
              userId: 'host-2',
              displayName: 'Bob',
              role: LeagueMemberRole.Host,
              joinedAtUtc: '2026-12-21T00:00:00Z',
            },
          ],
          invites: [
            {
              inviteId: 'inv-1',
              leagueId: 'league-1',
              email: 'pending@example.com',
              role: LeagueMemberRole.Host,
              createdAtUtc: '2026-12-21T00:00:00Z',
              expiresAtUtc: '2026-12-28T00:00:00Z',
              acceptedAtUtc: null,
              revokedAtUtc: null,
            },
          ],
        }),
    });

    const html = await renderToString(app);
    expect(html).toContain('Generate Host Invite Link');
    expect(html).toContain('Connect Existing Account (Exact Match)');
    expect(html).toContain('Alice');
    expect(html).toContain('Admin');
    expect(html).toContain('Bob');
    expect(html).toContain('Host');
    expect(html).toContain('pending@example.com');
    expect(html).toContain('Pending');
    expect(html).toContain('Revoke');
  });

  it('renders LeagueRosterTab with team members, join code, and Leave Team action (#67-s2)', async () => {
    const app = createSSRApp({
      render: () =>
        h(LeagueRosterTab, {
          league: {
            leagueId: 'l1',
            ownerUserId: 'u1',
            name: 'Tuesday Trivia',
            slug: 'tuesday-trivia',
            currentUserRole: LeagueMemberRole.Admin,
            settings: { ...DEFAULT_LEAGUE_SETTINGS, competitionFormat: CompetitionFormat.Teams },
            defaultRules: {
              scoring: {
                scoringMode: ScoringMode.Absolute,
                maxPoints: 1000,
                minPoints: 100,
                decayCurve: 0,
                titleWeightPercent: 50,
                firstSolverBonus: 0,
                streakBonusPerSong: 0,
                streakBonusCap: 0,
                wrongGuessPenalty: 0,
              },
              reveals: {
                startPercent: 0,
                endPercent: 100,
                intervalMs: 1500,
                revealOrder: RevealOrder.RareFirst,
                targetMode: RevealTargetMode.SharedBag,
                showWordStructure: ShowWordStructure.SpacesAndPunctuation,
              },
              matching: {
                typoTolerance: TypoTolerance.Standard,
                ignoreLeadingArticles: true,
                stripFeaturedArtists: true,
                requireBothTitleAndArtist: true,
                requiredTargets: RequiredTargets.TitleAndArtist,
              },
              pacing: {
                maxGuessesPerSong: 0,
                wrongGuessCooldownMs: 1500,
                endSongEarlyMode: EndSongEarlyMode.AllSolved,
                allowPlayerPass: true,
              },
              autoAdvanceEnabled: true,
              summaryDurationMs: 10000,
              scoreboardRevealIntervalMs: 1000,
              raffles: { enabled: false, rules: [], autoExcludeWinners: true, spinDurationMs: 3500 },
              theme: { ...DEFAULT_THEME_RULES },
            },
            createdAtUtc: '2026-12-21T00:00:00Z',
            updatedAtUtc: '2026-12-21T00:00:00Z',
          },
          teams: [
            {
              teamId: 't1',
              leagueId: 'l1',
              name: 'Quiztopher Nolan',
              captainUserId: 'u1',
              joinCode: 'ABC123',
              isArchived: false,
              isSoloEntity: false,
              createdAtUtc: '2026-12-21T00:00:00Z',
              members: [
                { userId: 'u1', displayName: 'Alice', role: LeagueTeamRole.Captain, joinedAtUtc: '2026-12-21T00:00:00Z' },
              ],
            },
          ],
          currentUserId: 'u1',
        }),
    });

    const html = await renderToString(app);
    expect(html).toContain('Quiztopher Nolan');
    expect(html).toContain('ABC123');
    expect(html).toContain('Captain');
    expect(html).toContain('Leave Team');
  });
});
