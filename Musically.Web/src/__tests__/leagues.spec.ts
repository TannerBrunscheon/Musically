import { describe, expect, it } from 'vitest';
import { createSSRApp, h } from 'vue';
import { renderToString } from 'vue/server-renderer';
import LeagueHostsSection from '@/components/leagues/LeagueHostsSection.vue';
import LeagueSettingsForm from '@/components/leagues/LeagueSettingsForm.vue';
import { DEFAULT_LEAGUE_SETTINGS, LeagueMemberRole } from '@/types/leagues';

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
    expect(html).toContain('bi-info-circle');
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
});
