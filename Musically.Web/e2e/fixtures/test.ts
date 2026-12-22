import { test as base, type BrowserContext, type Page } from '@playwright/test';
import {
  createAuthenticatedContext,
  uniqueSuffix,
  type AuthenticatedContext,
  type E2EUserOptions,
} from './auth';
import { attachHealthTracker, type HealthTracker } from './health';

export interface TrackedUser extends AuthenticatedContext {
  health: HealthTracker;
}

export interface E2EFixtures {
  baseUrl: string;
  createUser: (
    options: E2EUserOptions,
    healthOptions?: { ignoreConsolePatterns?: RegExp[] },
  ) => Promise<TrackedUser>;
  createGuestPage: (
    healthOptions?: { ignoreConsolePatterns?: RegExp[] },
  ) => Promise<{ context: BrowserContext; page: Page; health: HealthTracker }>;
  createLeagueViaApi: (
    owner: AuthenticatedContext,
    name: string,
    competitionFormat: 0 | 1,
  ) => Promise<{ leagueId: string; slug: string; name: string }>;
}

/**
 * Shared Playwright fixture providing isolated authenticated users, guest contexts,
 * automatic health-tracker assertions, teardown, and API seeding helpers.
 */
export const test = base.extend<E2EFixtures>({
  baseUrl: async ({ baseURL }, use) => {
    await use((baseURL ?? 'http://127.0.0.1:8080').replace(/\/+$/, ''));
  },

  createUser: async ({ browser, baseUrl }, use) => {
    const created: TrackedUser[] = [];
    await use(async (options, healthOptions) => {
      const auth = await createAuthenticatedContext(browser, baseUrl, options);
      const health = attachHealthTracker(auth.page, healthOptions);
      const tracked: TrackedUser = { ...auth, health };
      created.push(tracked);
      return tracked;
    });

    await Promise.all(created.map((u) => u.dispose()));
  },

  createGuestPage: async ({ browser, baseUrl }, use) => {
    const contexts: BrowserContext[] = [];
    await use(async (healthOptions) => {
      const context = await browser.newContext({ baseURL: baseUrl });
      const page = await context.newPage();
      const health = attachHealthTracker(page, healthOptions);
      contexts.push(context);
      return { context, page, health };
    });

    await Promise.all(contexts.map((c) => c.close()));
  },

  createLeagueViaApi: async ({ baseUrl }, use) => {
    await use(async (owner, name, competitionFormat) => {
      const origin = new URL(baseUrl).origin;
      const res = await owner.context.request.post(`${baseUrl}/api/leagues`, {
        headers: {
          Origin: origin,
          'X-Requested-With': 'XMLHttpRequest',
          'Content-Type': 'application/json',
        },
        data: {
          name,
          settings: {
            competitionFormat,
            maxTeamSize: 6,
            allowWalkInTeams: true,
            leagueAutoEnroll: true,
            requireRegisteredAccount: false,
            teamRosterPolicy: 1,
            regularsEnabled: true,
            regularDisplayLabel: 'Regular',
            regularPercent: 40,
            regularWindowSize: 10,
            regularCountExhibitionGames: true,
            showRegularOnStage: true,
          },
        },
      });
      if (!res.ok()) {
        throw new Error(`POST /api/leagues failed (${res.status()}): ${await res.text()}`);
      }
      const body = (await res.json()) as { leagueId: string; slug: string; name: string };
      return body;
    });
  },
});

export { expect } from '@playwright/test';
export { uniqueSuffix };
