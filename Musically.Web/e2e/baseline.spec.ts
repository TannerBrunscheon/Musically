import { expect, test, uniqueSuffix } from './fixtures/test';
import { assertDarkModeContrast, attachHealthTracker } from './fixtures/health';

test.describe('Baseline health, contrast & error UX', () => {
  test('anonymous primary routes render cleanly with valid dark-mode contrast', async ({ page }) => {
    // Visiting /leagues while signed out intentionally triggers a 401 from /api/leagues
    const health = attachHealthTracker(page, {
      ignoreConsolePatterns: [/401 \(Unauthorized\)/i],
    });

    for (const route of ['/', '/leagues', '/play']) {
      await page.goto(route, { waitUntil: 'networkidle' });
      await expect(page.locator('#app')).toBeVisible();
      await assertDarkModeContrast(page, `anon:${route}`);
    }

    health.assertClean();
  });

  test('authenticated routes (/host, /leagues, /profile) work via dev login cookie', async ({
    baseUrl,
    createUser,
  }) => {
    const suffix = uniqueSuffix();
    const user = await createUser({
      displayName: `E2E Base ${suffix}`,
      isAdmin: true,
    });

    const meRes = await user.context.request.get(`${baseUrl}/api/auth/me`);
    expect(meRes.status()).toBe(200);
    const meBody = await meRes.json();
    expect(meBody.authenticated).toBe(true);
    expect(meBody.displayName).toBe(`E2E Base ${suffix}`);

    const profileRes = await user.context.request.get(`${baseUrl}/api/profile/me`);
    expect(profileRes.status()).toBe(200);

    for (const route of ['/host', '/leagues', '/profile']) {
      await user.page.goto(route, { waitUntil: 'networkidle' });
      await expect(user.page.locator('#app')).toBeVisible();
      await assertDarkModeContrast(user.page, `auth:${route}`);
    }

    user.health.assertClean();
  });

  test('invalid invite token and nonexistent room fail gracefully without 5xx', async ({ page }) => {
    const health = attachHealthTracker(page, {
      ignoreConsolePatterns: [/404|400|not found|invalid/i],
    });

    await page.goto('/leagues/invite?token=invalid-e2e-token', { waitUntil: 'networkidle' });
    await expect(page.getByRole('main')).toContainText(/invalid|expired|not found|sign in/i);

    await page.goto('/play/ZZZZ99', { waitUntil: 'networkidle' });
    await expect(page.getByRole('heading', { name: /Join a Game/i })).toBeVisible();

    health.assertClean();
  });
});
