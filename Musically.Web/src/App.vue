<script setup lang="ts">
import { Menu, Music, X } from '@lucide/vue';
import { computed, onMounted, shallowRef } from 'vue';
import { RouterLink, RouterView, useRoute } from 'vue-router';
import { gameHubClient } from '@/services/gameHubClient';
import { useAuthStore } from '@/stores/useAuthStore';

const route = useRoute();
const authStore = useAuthStore();
const navOpen = shallowRef(false);
const hideNavbar = computed(() => Boolean(route.meta.hideNavbar));

onMounted(() => {
  void authStore.fetchMe();
});

function handleSignIn(): void {
  authStore.login(route.fullPath || '/');
}

async function handleSignOut(): Promise<void> {
  navOpen.value = false;
  await authStore.logout(() => gameHubClient.restartConnection());
}

function closeNav(): void {
  navOpen.value = false;
}
</script>

<template>
  <div class="ms-app-shell text-ink flex flex-col">
    <a href="#main-content" class="ms-skip-link sr-only focus:not-sr-only">
      Skip to main content
    </a>

    <header v-if="!hideNavbar" class="sticky top-0 z-40">
      <nav aria-label="Primary navigation" class="ms-navbar px-3 py-2.5">
        <div class="max-w-6xl mx-auto flex flex-wrap items-center justify-between gap-3">
          <RouterLink
            class="inline-flex items-center gap-2.5 text-white no-underline hover:text-white"
            to="/"
            @click="closeNav"
          >
            <span
              class="w-7 h-7 rounded-md bg-white text-canvas inline-flex items-center justify-center shrink-0 shadow-[0_3px_0_#de0f57]"
              aria-hidden="true"
            >
              <Music :size="15" :stroke-width="2.5" />
            </span>
            <span class="cp-poster text-2xl tracking-wide leading-none">Musically</span>
          </RouterLink>

          <button
            class="md:hidden ms-btn ms-btn-sm ms-btn-ghost p-2"
            type="button"
            aria-controls="mainNavbar"
            :aria-expanded="navOpen"
            aria-label="Toggle navigation"
            @click="navOpen = !navOpen"
          >
            <X v-if="navOpen" :size="20" aria-hidden="true" />
            <Menu v-else :size="20" aria-hidden="true" />
          </button>

          <div
            id="mainNavbar"
            class="w-full md:w-auto md:flex md:flex-1 md:items-center md:justify-between gap-4"
            :class="navOpen ? 'flex flex-col items-start pt-2 md:pt-0 md:flex-row' : 'hidden'"
          >
            <ul class="list-none m-0 p-0 flex flex-col md:flex-row md:items-center gap-1 md:gap-4 md:ml-4">
              <li>
                <RouterLink class="ms-nav-link" exact-active-class="ms-nav-active" to="/" @click="closeNav">
                  Home
                </RouterLink>
              </li>
              <li>
                <RouterLink class="ms-nav-link" active-class="ms-nav-active" to="/play" @click="closeNav">
                  Play
                </RouterLink>
              </li>
              <li>
                <RouterLink class="ms-nav-link" active-class="ms-nav-active" to="/host" @click="closeNav">
                  Host
                </RouterLink>
              </li>
              <li>
                <RouterLink class="ms-nav-link" active-class="ms-nav-active" to="/leagues" @click="closeNav">
                  Leagues
                </RouterLink>
              </li>
              <li>
                <RouterLink class="ms-nav-link" active-class="ms-nav-active" to="/profile" @click="closeNav">
                  Profile
                </RouterLink>
              </li>
            </ul>

            <div class="flex items-center gap-3 flex-wrap">
              <span v-if="!authStore.initialized && authStore.loading" class="text-xs text-ink-muted">
                Checking session...
              </span>

              <template v-else-if="authStore.isAuthenticated">
                <RouterLink
                  to="/profile"
                  class="text-sm text-ink no-underline font-medium inline-flex items-center gap-1.5 hover:text-accent"
                  @click="closeNav"
                >
                  <span>{{ authStore.displayName }}</span>
                  <span v-if="authStore.isAdmin" class="text-accent text-xs font-bold">(Admin)</span>
                </RouterLink>
                <button
                  type="button"
                  class="ms-btn ms-btn-sm ms-btn-ghost"
                  :disabled="authStore.loading"
                  @click="handleSignOut"
                >
                  Sign Out
                </button>
              </template>

              <template v-else>
                <span class="text-xs text-ink-muted">Guest Mode</span>
                <button
                  type="button"
                  class="ms-btn ms-btn-sm ms-btn-accent"
                  @click="handleSignIn"
                >
                  Sign In
                </button>
              </template>
            </div>
          </div>
        </div>
      </nav>
    </header>

    <main
      id="main-content"
      tabindex="-1"
      class="flex-1 flex flex-col ms-main-container w-full mx-auto"
      :class="hideNavbar ? 'px-3 md:px-4 py-3' : 'max-w-6xl px-3 py-4'"
    >
      <RouterView />
    </main>
  </div>
</template>
