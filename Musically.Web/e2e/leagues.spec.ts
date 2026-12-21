import { expect, test, uniqueSuffix } from './fixtures/test';
import { assertDarkModeContrast } from './fixtures/health';

test.describe('Weekly Leagues (#67), teams, standings, solo league & profile', () => {
  test('Team League lifecycle: team roster, captain hand-off, archive warning & guards', async ({
    createUser,
    createLeagueViaApi,
  }) => {
    const suffix = uniqueSuffix();
    const admin = await createUser({ displayName: `LAdmin-${suffix}`, isAdmin: true });
    const captain = await createUser({ displayName: `LCap-${suffix}` });
    // Last-member Leave Team intentionally triggers HTTP 409 archive_confirmation_required
    const mate = await createUser(
      { displayName: `LMate-${suffix}` },
      { ignoreConsolePatterns: [/409 \(Conflict\)/i, /403|forbidden/i] },
    );

    const { slug } = await createLeagueViaApi(admin, `E2E League ${suffix}`, 1);

    await admin.page.goto(`/leagues/${slug}`, { waitUntil: 'networkidle' });
    await assertDarkModeContrast(admin.page, `league-detail:${slug}`);

    // Non-admin visiting /manage sees guard warning (no 5xx)
    await mate.page.goto(`/leagues/${slug}/manage`, { waitUntil: 'networkidle' });
    await expect(mate.page.getByRole('main')).toContainText(
      /Admin access is required|forbidden|unauthorized/i,
    );

    // Persistent Team flow: Create -> Join by code -> Make Captain -> Leave -> last-member archive warning
    await captain.page.goto(`/leagues/${slug}`, { waitUntil: 'networkidle' });
    await captain.page.getByRole('button', { name: /^Roster$/i }).click();
    const teamName = `Wizards-${suffix}`;
    await captain.page.getByLabel(/Create a League Team/i).fill(teamName);
    await captain.page.getByRole('button', { name: /Create Team/i }).click();
    await expect(captain.page.getByRole('heading', { name: teamName })).toBeVisible({
      timeout: 15_000,
    });

    const joinCode = (
      await captain.page.getByRole('main').locator('code').first().innerText()
    ).trim();
    expect(joinCode.length).toBeGreaterThanOrEqual(4);

    await mate.page.goto(`/leagues/${slug}`, { waitUntil: 'networkidle' });
    await mate.page.getByRole('button', { name: /^Roster$/i }).click();
    await mate.page.getByLabel(/Join Team by Code/i).fill(joinCode);
    await mate.page.getByRole('button', { name: /Join Team/i }).click();
    await expect(mate.page.locator('.alert-success')).toContainText(`Joined ${teamName}`, {
      timeout: 15_000,
    });

    // Captain transfers Captain to mate and leaves cleanly
    await captain.page.reload({ waitUntil: 'networkidle' });
    await captain.page.getByRole('button', { name: /^Roster$/i }).click();
    await captain.page.getByRole('button', { name: /Make Captain/i }).first().click();
    await expect(captain.page.locator('.alert-success')).toContainText(/is now Captain/i, {
      timeout: 15_000,
    });
    await captain.page.getByRole('button', { name: /Leave Team/i }).click();
    await expect(captain.page.locator('.alert-success')).toContainText(`Left ${teamName}`, {
      timeout: 15_000,
    });

    // Mate is now last member -> Leave triggers archive confirmation warning (409)
    await mate.page.reload({ waitUntil: 'networkidle' });
    await mate.page.getByRole('button', { name: /^Roster$/i }).click();
    await mate.page.getByRole('button', { name: /Leave Team/i }).click();
    await expect(mate.page.locator('.alert-warning')).toContainText(/Archive/i, { timeout: 15_000 });
    await mate.page.getByRole('button', { name: /Leave & Archive Team/i }).click();
    await expect(mate.page.locator('.alert-success')).toContainText(/archived/i, { timeout: 15_000 });

    // Create League Match binding check (/host?league=<slug> shows League Default)
    await admin.page.goto(`/host?league=${slug}`, { waitUntil: 'networkidle' });
    await expect(admin.page.getByRole('main')).toContainText(/League Default/i, { timeout: 15_000 });

    // Profile stats page renders cleanly
    await admin.page.goto('/profile', { waitUntil: 'networkidle' });
    await expect(admin.page.getByText(/Games Played/i)).toBeVisible();
    await assertDarkModeContrast(admin.page, 'profile');

    admin.health.assertClean();
    captain.health.assertClean();
    mate.health.assertClean();
  });

  test('Solo League hides team format rules and renders individual roster copy', async ({
    createUser,
    createLeagueViaApi,
  }) => {
    const suffix = uniqueSuffix();
    const admin = await createUser({ displayName: `SAdmin-${suffix}`, isAdmin: true });
    const { slug } = await createLeagueViaApi(admin, `Solo League ${suffix}`, 0);

    await admin.page.goto(`/leagues/${slug}`, { waitUntil: 'networkidle' });
    await admin.page.getByRole('button', { name: /^Roster$/i }).click();
    await expect(admin.page.getByRole('heading', { name: /Solo League Roster/i })).toBeVisible();
    await assertDarkModeContrast(admin.page, `solo-league:${slug}`);

    admin.health.assertClean();
  });
});
