import { createPinia, setActivePinia } from 'pinia';
import { type Component, type ComponentInternalInstance, createSSRApp, h } from 'vue';
import { renderToString } from 'vue/server-renderer';
import HostSetupPanel from '@/components/host/setup/HostSetupPanel.vue';
import { useAuthStore } from '@/stores/useAuthStore';
import type { PerRoundSourceConfig, SpotifyPlaylistSummary } from '@/types/game';
import HostView from '@/views/HostView.vue';
import { createTestRouter } from './testRouter';

export interface HostSetupViewExposed {
  providerTypeInput: { value: string };
  perRoundOverrides: { value: Record<number, PerRoundSourceConfig> };
  selectedSpotifyPlaylistId: { value: string };
  spotifyPlaylists: { value: SpotifyPlaylistSummary[] };
  spotifyConnected: { value: boolean | null };
  spotifyConfigured: { value: boolean | null };
  handleCreateRoom: () => Promise<void> | void;
  handleDisconnectSpotify: () => Promise<void>;
  handleConnectSpotify: () => void;
}

export function createAuthenticatedHostPinia() {
  const pinia = createPinia();
  setActivePinia(pinia);
  const activeAuth = useAuthStore();
  activeAuth.initialized = true;
  activeAuth.user = {
    userId: '11111111-1111-4111-8111-111111111111',
    displayName: 'DJ Host',
    avatarUrl: null,
    isAdmin: false,
  };
  return { pinia, activeAuth };
}

export async function renderViewWithExposed<TExposed>(
  viewComponent: Component,
  routePath: string,
  configureExposed?: (exposed: TExposed) => void,
  options: { authenticateHost?: boolean } = {},
): Promise<{ html: string; exposed: TExposed }> {
  const pinia = options.authenticateHost
    ? createAuthenticatedHostPinia().pinia
    : createPinia();
  if (!options.authenticateHost) {
    setActivePinia(pinia);
  }

  const router = createTestRouter(routePath);
  await router.isReady();

  let captured!: TExposed;
  const app = createSSRApp({ render: () => h(viewComponent) });
  app.use(pinia);
  app.use(router);
  app.mixin({
    created(this: { $: ComponentInternalInstance }) {
      if (this.$.type === viewComponent) {
        captured = this.$.exposed as unknown as TExposed;
        configureExposed?.(captured);
      }
    },
  });

  const html = await renderToString(app);
  return { html, exposed: captured };
}

export async function renderHostSetupForTest(
  path: string,
  options: { selectSpotify?: boolean } = {},
): Promise<{ html: string; exposed: HostSetupViewExposed }> {
  const { pinia } = createAuthenticatedHostPinia();
  const r = createTestRouter(path);
  await r.isReady();

  let hostExposed: HostSetupViewExposed | null = null;
  const app = createSSRApp({ render: () => h(HostView) });
  app.use(pinia);
  app.use(r);
  app.mixin({
    created(this: { $: ComponentInternalInstance }) {
      if (this.$.type === HostSetupPanel) {
        hostExposed = this.$.exposed as unknown as HostSetupViewExposed;
        if (options.selectSpotify) {
          hostExposed.providerTypeInput.value = 'spotify';
        }
      }
    },
  });

  const html = await renderToString(app);
  if (!hostExposed) {
    throw new Error('Expected HostSetupPanel instance to be captured during render.');
  }
  return { html, exposed: hostExposed };
}
