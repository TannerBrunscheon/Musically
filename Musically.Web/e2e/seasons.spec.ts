import { expect, test, uniqueSuffix } from './fixtures/test';
import { assertDarkModeContrast } from './fixtures/health';

test.describe('Optional Season Management (#122)', () => {
  test('Seasons stay hidden when disabled and activate cleanly from the dedicated Seasons tab', async ({
    createUser,
    createLeagueViaApi,
  }) => {
    const suffix = uniqueSuffix();
    const admin = await createUser({ displayName: `SAdmin-${suffix}`, isAdmin: true });
    const { slug } = await createLeagueViaApi(admin, `E2E Seasons ${suffix}`, 0);

    // Seasons disabled by default -> no Season History tab on League detail page
    await admin.page.goto(`/leagues/${slug}`, { waitUntil: 'networkidle' });
    await expect(admin.page.getByRole('button', { name: 'Season History' })).toHaveCount(0);
    await assertDarkModeContrast(admin.page, `seasons-disabled-detail:${slug}`);

    await admin.page.getByRole('link', { name: 'Manage' }).click();
    await admin.page.waitForURL(/\/manage/);

    // Open dedicated Seasons tab
    await admin.page.getByRole('button', { name: 'Seasons' }).click();
    await expect(admin.page.getByRole('heading', { name: 'Seasons' })).toBeVisible();
    await assertDarkModeContrast(admin.page, `seasons-manage-disabled:${slug}`);

    // Enable optional Seasons
    await admin.page.locator('#seasons-enabled-toggle').click();
    await expect(admin.page.getByText('Seasons enabled for this League.')).toBeVisible();

    // Start Season 1
    await admin.page.locator('#new-season-name').fill('E2E Fall 2026');
    await admin.page.getByRole('button', { name: 'Start New Season' }).click();
    await expect(admin.page.getByText('Season 1 — E2E Fall 2026')).toBeVisible();
    await assertDarkModeContrast(admin.page, `seasons-manage-open:${slug}`);

    // Archive Season 1 (0 matches -> clean archive with no champion)
    await admin.page.getByRole('button', { name: /Complete & Archive Season/i }).click();
    await expect(admin.page.getByText(/Archived E2E Fall 2026/i)).toBeVisible();

    // Verify Season History tab appears on League Detail
    await admin.page.goto(`/leagues/${slug}`, { waitUntil: 'networkidle' });
    await expect(admin.page.getByRole('button', { name: 'Season History' })).toBeVisible();
    await admin.page.getByRole('button', { name: 'Season History' }).click();
    await expect(admin.page.getByText('Season 1 — E2E Fall 2026')).toBeVisible();
    await assertDarkModeContrast(admin.page, `seasons-history-tab:${slug}`);
  });
});
