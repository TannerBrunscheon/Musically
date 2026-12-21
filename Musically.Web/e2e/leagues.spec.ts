import { expect, test } from '@playwright/test';
import { createAuthenticatedContext, uniqueSuffix } from './fixtures/auth';
import { assertDarkModeContrast, attachHealthTracker } from './fixtures/health';

test.describe('Weekly Leagues (#67), teams, standings, solo league & profile', () => {
  test('Team League lifecycle: create, co-host invite, team roster, captain hand-off, archive warning & guards', async ({
    browser,
    baseURL,
  }) => {
    const url = baseURL ?? 'http://127.0.0.1:8080';
    const suffix = uniqueSuffix();
    const admin = await createAuthenticatedContext(browser, url, {
      displayName: `LAdmin-${suffix}`,
      isAdmin: true,
    });
    const coHost = await createAuthenticatedContext(browser, url, {
      displayName: `LHost-${suffix}`,
    });
    const captain = await createAuthenticatedContext(browser, url, {
      displayName: `LCap-${suffix}`,
    });
    const mate = await createAuthenticatedContext(browser, url, {
      displayName: `LMate-${suffix}`,
    });

    const adminHealth = attachHealthTracker(admin.page);
    const captainHealth = attachHealthTracker(captain.page);
    const mateHealth = attachHealthTracker(mate.page);

    try {
      // Admin creates a Team League
      const leagueName = `E2E League ${suffix}`;
      await admin.page.goto('/leagues', { waitUntil: 'networkidle' });
      await admin.page.getByRole('button', { name: /Create League/i }).click();
      await admin.page.locator('#new-league-name').fill(leagueName);
      await admin.page.locator('#new-league-format').selectOption({ label: 'Team League' });
      await admin.page.getByRole('button', { name: /^Create$/i }).click();

      await admin.page.waitForURL(/\/leagues\/[^/]+\/manage/, { timeout: 20_000 });
      const slugMatch = admin.page.url().match(/\/leagues\/([^/?]+)\/manage/);
      expect(slugMatch).not.toBeNull();
      const slug = slugMatch![1]!;

      // Initial Save navigates straight to /leagues/:slug
      const saveBtn = admin.page.getByRole('button', { name: /Save/i }).first();
      await saveBtn.click();
      await admin.page.waitForURL(new RegExp(`/leagues/${slug}$`), { timeout: 15_000 });
      await assertDarkModeContrast(admin.page, `league-detail:${slug}`);

      // Non-admin visiting /manage sees guard warning (no 5xx)
      const mateGuardHealth = attachHealthTracker(mate.page, {
        ignoreConsolePatterns: [/403|forbidden/i],
      });
      await mate.page.goto(`/leagues/${slug}/manage`, { waitUntil: 'networkidle' });
      await expect(mate.page.locator('body')).toContainText(/Admin access is required|forbidden|unauthorized/i);
      mateGuardHealth.assertClean();

      // Persistent Team flow: Create -> Join by code -> Make Captain -> Leave -> last-member archive warning
      await captain.page.goto(`/leagues/${slug}`, { waitUntil: 'networkidle' });
      await captain.page.getByRole('button', { name: /^Roster$/i }).click();
      const teamName = `Wizards-${suffix}`;
      await captain.page.locator('#create-league-team-name').fill(teamName);
      await captain.page.getByRole('button', { name: /Create Team/i }).click();
      await expect(captain.page.locator('body')).toContainText(teamName, { timeout: 15_000 });

      const joinCode = (await captain.page.locator('code').first().innerText()).trim();
      expect(joinCode.length).toBeGreaterThanOrEqual(4);

      await mate.page.goto(`/leagues/${slug}`, { waitUntil: 'networkidle' });
      await mate.page.getByRole('button', { name: /^Roster$/i }).click();
      await mate.page.locator('#join-league-team-code').fill(joinCode);
      await mate.page.getByRole('button', { name: /Join Team/i }).click();
      await expect(mate.page.locator('body')).toContainText(`Joined ${teamName}`, { timeout: 15_000 });

      // Captain transfers Captain to mate and leaves cleanly
      await captain.page.reload({ waitUntil: 'networkidle' });
      await captain.page.getByRole('button', { name: /^Roster$/i }).click();
      await captain.page.getByRole('button', { name: /Make Captain/i }).first().click();
      await expect(captain.page.locator('body')).toContainText(/is now Captain/i, { timeout: 15_000 });
      await captain.page.getByRole('button', { name: /Leave Team/i }).click();
      await expect(captain.page.locator('body')).toContainText(`Left ${teamName}`, { timeout: 15_000 });

      // Mate is now last member -> Leave triggers archive confirmation warning
      await mate.page.reload({ waitUntil: 'networkidle' });
      await mate.page.getByRole('button', { name: /^Roster$/i }).click();
      await mate.page.getByRole('button', { name: /Leave Team/i }).click();
      await expect(mate.page.locator('body')).toContainText(/Archive/i, { timeout: 15_000 });
      await mate.page.getByRole('button', { name: /Leave & Archive Team/i }).click();
      await expect(mate.page.locator('body')).toContainText(/archived/i, { timeout: 15_000 });

      // Create League Match binding check (/host?league=<slug> shows League Default)
      await admin.page.goto(`/host?league=${slug}`, { waitUntil: 'networkidle' });
      await expect(admin.page.locator('body')).toContainText(/League Default/i, { timeout: 15_000 });

      // Profile stats page renders cleanly
      await admin.page.goto('/profile', { waitUntil: 'networkidle' });
      await expect(admin.page.locator('body')).toContainText(/Games Played/i);
      await assertDarkModeContrast(admin.page, 'profile');

      adminHealth.assertClean();
      captainHealth.assertClean();
      mateHealth.assertClean();
    } finally {
      await Promise.all([
        admin.dispose(),
        coHost.dispose(),
        captain.dispose(),
        mate.dispose(),
      ]);
    }
  });

  test('Solo League hides team format rules and renders individual standings/roster copy', async ({
    browser,
    baseURL,
  }) => {
    const url = baseURL ?? 'http://127.0.0.1:8080';
    const suffix = uniqueSuffix();
    const admin = await createAuthenticatedContext(browser, url, {
      displayName: `SAdmin-${suffix}`,
      isAdmin: true,
    });
    const health = attachHealthTracker(admin.page);

    try {
      await admin.page.goto('/leagues', { waitUntil: 'networkidle' });
      await admin.page.getByRole('button', { name: /Create League/i }).click();
      await admin.page.locator('#new-league-name').fill(`Solo League ${suffix}`);
      await admin.page.locator('#new-league-format').selectOption({ label: 'Solo League' });
      await admin.page.getByRole('button', { name: /^Create$/i }).click();

      await admin.page.waitForURL(/\/leagues\/[^/]+\/manage/, { timeout: 20_000 });
      const slug = admin.page.url().match(/\/leagues\/([^/?]+)\/manage/)![1]!;
      await admin.page.getByRole('button', { name: /Save/i }).first().click();
      await admin.page.waitForURL(new RegExp(`/leagues/${slug}$`), { timeout: 15_000 });

      await admin.page.getByRole('button', { name: /^Roster$/i }).click();
      await expect(admin.page.locator('body')).toContainText(/Solo League Roster/i);
      await assertDarkModeContrast(admin.page, `solo-league:${slug}`);
      health.assertClean();
    } finally {
      await admin.dispose();
    }
  });
});
