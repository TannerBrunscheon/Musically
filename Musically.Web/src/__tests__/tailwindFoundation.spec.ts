import { createPinia } from 'pinia';
import { describe, expect, it } from 'vitest';
import { createSSRApp } from 'vue';
import { createMemoryHistory, createRouter } from 'vue-router';
import { renderToString } from 'vue/server-renderer';
import App from '@/App.vue';
import HomeView from '@/views/HomeView.vue';

function makeRouter() {
  return createRouter({
    history: createMemoryHistory(),
    routes: [
      { path: '/', name: 'home', component: HomeView },
      { path: '/play/:roomCode?', name: 'play', component: { template: '<div />' } },
      { path: '/host/:roomCode?', name: 'host', component: { template: '<div />' } },
      { path: '/leagues', name: 'leagues', component: { template: '<div />' } },
      { path: '/profile', name: 'profile', component: { template: '<div />' } },
    ],
  });
}

describe('Tailwind v4 + Club Pop foundation (#170 / #169 Slice 1)', () => {
  it('renders App shell with Club Pop wordmark, Lucide brand icon, semantic classes, and zero bi- classes', async () => {
    const router = makeRouter();
    await router.push('/');
    await router.isReady();

    const app = createSSRApp(App);
    app.use(createPinia());
    app.use(router);

    const html = await renderToString(app);
    expect(html).toContain('<header');
    expect(html).toContain('<main');
    expect(html).toContain('<svg');
    expect(html).toContain('cp-poster');
    expect(html).toContain('ms-nav-link');
    expect(html).toContain('ms-btn-accent');
    expect(html).not.toContain('bi-');
  });

  it('renders de-SaaS HomeView with Poster Caps headline, 6-slot room code input, tactile CTA, and no API badge', async () => {
    const router = makeRouter();
    await router.push('/');
    await router.isReady();

    const app = createSSRApp(HomeView);
    app.use(createPinia());
    app.use(router);

    const html = await renderToString(app);
    expect(html).toContain('Solve the Track Before');
    expect(html).toContain('the Board Fills.');
    expect(html).toContain('cp-poster');
    expect(html).toContain('cp-btn-accent');
    expect(html).toContain('id="quickJoinRoomCode"');
    expect(html.match(/cp-code-slot/g)?.length).toBeGreaterThanOrEqual(6);
    expect(html).not.toContain('API:');
    expect(html).not.toContain('bi-');
    expect(html).not.toContain('btn-warning');
    expect(html).not.toContain('form-control');
  });
});
