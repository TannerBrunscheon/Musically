import type { Browser, BrowserContext, Page } from '@playwright/test';
import { randomUUID } from 'node:crypto';

export interface DevAuthSession {
  authenticated: boolean;
  userId: string;
  displayName: string;
  avatarUrl: string | null;
  isAdmin: boolean;
}

export interface E2EUserOptions {
  email?: string;
  displayName: string;
  isAdmin?: boolean;
  playerSessionId?: string;
}

export interface AuthenticatedContext {
  context: BrowserContext;
  page: Page;
  session: DevAuthSession;
  email: string;
  playerSessionId: string;
  dispose: () => Promise<void>;
}

export function uniqueSuffix(length = 6): string {
  return randomUUID().replace(/-/g, '').slice(0, length);
}

/**
 * Authenticates a Playwright BrowserContext via the strictly gated local/CI dev login endpoint.
 * Never enabled outside Development/Testing + Auth:EnableDevLogin=true.
 */
export async function loginContextAs(
  context: BrowserContext,
  baseURL: string,
  options: E2EUserOptions,
): Promise<DevAuthSession> {
  const email = (options.email ?? `e2e-${uniqueSuffix(8)}@musically.local`).toLowerCase();
  const origin = new URL(baseURL).origin;
  const response = await context.request.post(`${baseURL}/api/dev/auth/login`, {
    headers: {
      Origin: origin,
      'X-Requested-With': 'XMLHttpRequest',
      'Content-Type': 'application/json',
    },
    data: {
      email,
      displayName: options.displayName,
      isAdmin: options.isAdmin ?? false,
    },
  });

  if (!response.ok()) {
    const body = await response.text();
    throw new Error(
      `POST /api/dev/auth/login failed (${response.status()}). Ensure the API runs with ASPNETCORE_ENVIRONMENT=Development and ENABLE_DEV_LOGIN=true. Body: ${body}`,
    );
  }

  return (await response.json()) as DevAuthSession;
}

export async function createAuthenticatedContext(
  browser: Browser,
  baseURL: string,
  options: E2EUserOptions,
): Promise<AuthenticatedContext> {
  const email = (options.email ?? `e2e-${uniqueSuffix(8)}@musically.local`).toLowerCase();
  const playerSessionId = options.playerSessionId ?? randomUUID();
  const context = await browser.newContext({ baseURL });

  await context.addInitScript((sessionId: string) => {
    window.localStorage.setItem('musically.playerSessionId', sessionId);
  }, playerSessionId);

  const session = await loginContextAs(context, baseURL, {
    ...options,
    email,
  });

  const page = await context.newPage();

  return {
    context,
    page,
    session,
    email,
    playerSessionId,
    dispose: async () => {
      await context.close();
    },
  };
}
