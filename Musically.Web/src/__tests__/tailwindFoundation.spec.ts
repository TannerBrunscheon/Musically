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

describe('Tailwind v4 + Lucide foundation (#170 Slice 1)', () => {
  it('renders App shell with Lucide SVG icons, semantic classes, and zero bi- classes', async () => {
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
    expect(html).toContain('ms-nav-link');
    expect(html).toContain('ms-btn-accent');
    expect(html).not.toContain('bi-');
  });

  it('renders HomeView with Tailwind layout, semantic primitives, Lucide SVGs, and zero bi- classes', async () => {
    const router = makeRouter();
    await router.push('/');
    await router.isReady();

    const app = createSSRApp(HomeView);
    app.use(createPinia());
    app.use(router);

    const html = await renderToString(app);
    expect(html).toContain('Guess the Track Before the Board Fills');
    expect(html).toContain('ms-input');
    expect(html).toContain('ms-btn-primary');
    expect(html).toContain('ms-btn-outline-accent');
    expect(html).toContain('<svg');
    expect(html).not.toContain('bi-');
    expect(html).not.toContain('btn-warning');
    expect(html).not.toContain('form-control');
  });
});
