#!/usr/bin/env node
/**
 * Automated live environment smoke test for Musically (local Caddy or Railway test).
 * Usage:
 *   node scripts/smoke-test.mjs [baseUrl] [--allow-unconfigured-auth]
 *
 * Examples:
 *   node scripts/smoke-test.mjs https://musically-test.northforty.dev
 *   node scripts/smoke-test.mjs http://127.0.0.1:8080 --allow-unconfigured-auth
 */
import { createRequire } from 'node:module';
import assert from 'node:assert/strict';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const repoRoot = path.resolve(__dirname, '..');
const require = createRequire(import.meta.url);
const signalR = require(path.join(repoRoot, 'Musically.Web', 'node_modules', '@microsoft', 'signalr'));

const args = process.argv.slice(2);
const allowUnconfiguredAuth = args.includes('--allow-unconfigured-auth');
const baseUrl = (args.find((a) => !a.startsWith('--')) ?? 'https://musically-test.northforty.dev').replace(/\/+$/, '');

let passed = 0;
let failed = 0;

async function check(name, fn) {
  try {
    const detail = await fn();
    passed += 1;
    console.log(`PASS  ${name}${detail ? ` — ${detail}` : ''}`);
  } catch (err) {
    failed += 1;
    console.error(`FAIL  ${name} — ${err instanceof Error ? err.message : String(err)}`);
  }
}

console.log(`Running Musically smoke suite against: ${baseUrl}\n`);

await check('SPA / serves index.html', async () => {
  const res = await fetch(`${baseUrl}/`);
  assert.equal(res.status, 200);
  const html = await res.text();
  assert.ok(html.includes('id="app"'), 'Missing #app root element');
  return '200 OK';
});

await check('GET /api/health reports connected Postgres', async () => {
  const res = await fetch(`${baseUrl}/api/health`);
  assert.equal(res.status, 200);
  const body = await res.json();
  assert.equal(body.status, 'healthy');
  assert.equal(body.database, 'connected');
  return `status=${body.status}, db=${body.database}`;
});

await check('GET /api/auth/me anonymous returns authenticated:false', async () => {
  const res = await fetch(`${baseUrl}/api/auth/me`);
  assert.equal(res.status, 200);
  const body = await res.json();
  assert.equal(body.authenticated, false);
  return 'authenticated=false';
});

await check('GET /api/auth/login?returnUrl=/host challenges Logto OIDC cleanly', async () => {
  const res = await fetch(`${baseUrl}/api/auth/login?returnUrl=/host`, { redirect: 'manual' });
  if (allowUnconfiguredAuth && res.status === 503) {
    const body = await res.json();
    assert.equal(body.error, 'auth_not_configured');
    return '503 auth_not_configured (allowed locally)';
  }
  assert.equal(res.status, 302, `Expected 302 redirect to Logto, got ${res.status}`);
  const location = res.headers.get('location') ?? '';
  assert.ok(location.includes('/oidc/auth'), `Unexpected redirect Location: ${location}`);
  const redirectUri = new URL(location).searchParams.get('redirect_uri');
  assert.equal(
    redirectUri,
    `${baseUrl}/api/auth/callback`,
    `OIDC redirect_uri mismatch (check proxy X-Forwarded-Proto): ${redirectUri}`,
  );
  return `302 -> ${location.split('?')[0]} (redirect_uri=${redirectUri})`;
});

await check('GET /api/auth/login rejects open redirects', async () => {
  const res = await fetch(`${baseUrl}/api/auth/login?returnUrl=https://evil.example`, { redirect: 'manual' });
  assert.equal(res.status, 400);
  const body = await res.json();
  assert.equal(body.error, 'invalid_return_url');
  return '400 invalid_return_url';
});

for (const route of ['/api/profile/me', '/api/tracks', '/api/music/spotify/token', '/api/music/spotify/playlists']) {
  await check(`Unauthenticated GET ${route} returns 401 JSON`, async () => {
    const res = await fetch(`${baseUrl}${route}`, { redirect: 'manual' });
    assert.equal(res.status, 401);
    const body = await res.json();
    assert.equal(body.error, 'unauthorized');
    return '401 unauthorized';
  });
}

await check('POST /api/auth/logout without CSRF header returns 403', async () => {
  const res = await fetch(`${baseUrl}/api/auth/logout`, { method: 'POST', redirect: 'manual' });
  assert.equal(res.status, 403);
  const body = await res.json();
  assert.equal(body.error, 'csrf_validation_failed');
  return '403 csrf_validation_failed';
});

await check('GET /api/music/providers lists local (connected) and spotify', async () => {
  const res = await fetch(`${baseUrl}/api/music/providers`);
  assert.equal(res.status, 200);
  const providers = await res.json();
  const local = providers.find((p) => p.providerType === 'local');
  const spotify = providers.find((p) => p.providerType === 'spotify');
  assert.ok(local && local.connected === true, 'Expected local provider connected');
  assert.ok(spotify, 'Expected spotify provider entry');
  return `local=connected, spotify.configured=${spotify.configured}`;
});

await check('GET /media/{demo-01} supports HTTP 206 Partial Content seeking', async () => {
  const res = await fetch(`${baseUrl}/media/00000000-0000-4000-8000-000000000001`, {
    headers: { Range: 'bytes=0-1023' },
  });
  assert.equal(res.status, 206);
  const contentType = res.headers.get('content-type') ?? '';
  const contentRange = res.headers.get('content-range') ?? '';
  assert.ok(contentType.includes('audio/mpeg'), `Unexpected content-type: ${contentType}`);
  assert.ok(contentRange.startsWith('bytes 0-1023/'), `Unexpected content-range: ${contentRange}`);
  const buf = await res.arrayBuffer();
  assert.equal(buf.byteLength, 1024);
  return `206 (${contentRange})`;
});

await check('GET /media rejects unknown track IDs & non-GUID paths with 404', async () => {
  const unknown = await fetch(`${baseUrl}/media/00000000-0000-4000-8000-000000000099`);
  assert.equal(unknown.status, 404);
  const nonGuid = await fetch(`${baseUrl}/media/not-a-valid-guid`);
  assert.equal(nonGuid.status, 404);
  const backslashTraversal = await fetch(`${baseUrl}/media/..%5CProgram.cs`);
  assert.equal(backslashTraversal.status, 404);
  return '404';
});

await check('SignalR WebSocket /hubs/game connects (skipNegotiation) and enforces Host [Authorize]', async () => {
  const wsUrl = `${baseUrl}/hubs/game`;
  const conn = new signalR.HubConnectionBuilder()
    .withUrl(wsUrl, {
      skipNegotiation: true,
      transport: signalR.HttpTransportType.WebSockets,
      headers: { Origin: baseUrl },
    })
    .configureLogging(signalR.LogLevel.Error)
    .build();

  try {
    await conn.start();
    assert.equal(conn.state, signalR.HubConnectionState.Connected);

    await assert.rejects(
      () => conn.invoke('CreateGameRoom', 'SmokeHost', 5, 1, 'local', null, null, 0, null, null),
      /unauthorized/i,
    );

    await assert.rejects(
      () => conn.invoke('JoinRoomAsPlayer', 'ZZZZ99', crypto.randomUUID(), 'GuestSmoke'),
      /not found/i,
    );
    return 'WebSocket connected + [Authorize] & HubException verified';
  } finally {
    await conn.stop().catch(() => {});
  }
});

console.log(`\nSummary: ${passed} passed, ${failed} failed.`);
if (failed > 0) {
  process.exit(1);
}
