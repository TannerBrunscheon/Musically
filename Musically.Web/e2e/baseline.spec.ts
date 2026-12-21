import { expect, test } from '@playwright/test';
import { createAuthenticatedContext, uniqueSuffix } from './fixtures/auth';
import { assertDarkModeContrast, attachHealthTracker } from './fixtures/health';

test.describe('Baseline health, contrast & error UX', () => {
  test('anonymous primary routes render cleanly with valid dark-mode contrast', async ({ page }) => {
    const health = attachHealthTracker(page);

    for (const route of ['/', '/leagues', '/play']) {
      await page.goto(route, { waitUntil: 'networkidle' });
      await expect(page.locator('#app')).toBeVisible();
      await assertDarkModeContrast(page, `anon:${route}`);
    }

    health.assertClean();
  });

  test('authenticated routes (/host, /leagues, /profile) work via dev login cookie', async ({
    browser,
    baseURL,
  }) => {
    const url = baseURL ?? 'http://127.0.0.1:8080';
    const suffix = uniqueSuffix();
    const user = await createAuthenticatedContext(browser, url, {
      displayName: `E2E Base ${suffix}`,
      isAdmin: true,
    });
    const health = attachHealthTracker(user.page);

    try {
      const meRes = await user.context.request.get(`${url}/api/auth/me`);
      expect(meRes.status()).toBe(200);
      const meBody = await meRes.json();
      expect(meBody.authenticated).toBe(true);
      expect(meBody.displayName).toBe(`E2E Base ${suffix}`);

      const profileRes = await user.context.request.get(`${url}/api/profile/me`);
      expect(profileRes.status()).toBe(200);

      for (const route of ['/host', '/leagues', '/profile']) {
        await user.page.goto(route, { waitUntil: 'networkidle' });
        await expect(user.page.locator('#app')).toBeVisible();
        await assertDarkModeContrast(user.page, `auth:${route}`);
      }

      health.assertClean();
    } finally {
      await user.dispose();
    }
  });

  test('invalid invite token and nonexistent room fail gracefully without 5xx', async ({ page }) => {
    const health = attachHealthTracker(page, {
      ignoreConsolePatterns: [/404|400|not found|invalid/i],
    });

    await page.goto('/leagues/invite?token=invalid-e2e-token', { waitUntil: 'networkidle' });
    await expect(page.locator('#app')).toBeVisible();
    await expect(page.locator('body')).toContainText(/invalid|expired|not found|sign in/i);

    await page.goto('/play/ZZZZ99', { waitUntil: 'networkidle' });
    await expect(page.locator('#app')).toBeVisible();

    health.assertClean();
  });
});
