<script setup lang="ts">
import { computed, onMounted, ref } from 'vue';
import { RouterLink, RouterView, useRoute } from 'vue-router';
import { gameHubClient } from '@/services/gameHubClient';
import { useAuthStore } from '@/stores/useAuthStore';

const route = useRoute();
const authStore = useAuthStore();
const navOpen = ref(false);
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
  <div class="ms-app-shell text-light d-flex flex-column">
    <a href="#main-content" class="ms-skip-link visually-hidden-focusable">
      Skip to main content
    </a>
    <header v-if="!hideNavbar" class="sticky-top">
      <nav aria-label="Primary navigation" class="navbar navbar-expand-md navbar-dark ms-navbar px-3 py-2">
        <div class="container-xl px-0">
          <RouterLink class="navbar-brand fw-bold d-flex align-items-center gap-2" to="/" @click="closeNav">
            <i class="bi bi-music-note-beamed text-warning"></i>
            <span>Musically</span>
          </RouterLink>

          <button
            class="navbar-toggler border-secondary"
            type="button"
            aria-controls="mainNavbar"
            :aria-expanded="navOpen"
            aria-label="Toggle navigation"
            @click="navOpen = !navOpen"
          >
            <span class="navbar-toggler-icon"></span>
          </button>

          <div id="mainNavbar" class="collapse navbar-collapse" :class="{ show: navOpen }">
            <ul class="navbar-nav me-auto mb-2 mb-md-0 gap-md-2">
              <li class="nav-item">
                <RouterLink class="nav-link" exact-active-class="ms-nav-active" to="/" @click="closeNav">
                  Home
                </RouterLink>
              </li>
              <li class="nav-item">
                <RouterLink class="nav-link" active-class="ms-nav-active" to="/play" @click="closeNav">
                  Play
                </RouterLink>
              </li>
              <li class="nav-item">
                <RouterLink class="nav-link" active-class="ms-nav-active" to="/host" @click="closeNav">
                  Host
                </RouterLink>
              </li>
              <li class="nav-item">
                <RouterLink class="nav-link" active-class="ms-nav-active" to="/leagues" @click="closeNav">
                  Leagues
                </RouterLink>
              </li>
              <li class="nav-item">
                <RouterLink class="nav-link" active-class="ms-nav-active" to="/profile" @click="closeNav">
                  Profile
                </RouterLink>
              </li>
            </ul>

            <div class="d-flex align-items-center gap-3 flex-wrap">
              <span v-if="!authStore.initialized && authStore.loading" class="small text-secondary">
                Checking session...
              </span>

              <template v-else-if="authStore.isAuthenticated">
                <RouterLink
                  to="/profile"
                  class="small text-light text-decoration-none fw-medium d-inline-flex align-items-center gap-2"
                  @click="closeNav"
                >
                  <span>{{ authStore.displayName }}</span>
                  <span v-if="authStore.isAdmin" class="text-warning small">(Admin)</span>
                </RouterLink>
                <button
                  type="button"
                  class="btn btn-sm ms-btn-ghost"
                  :disabled="authStore.loading"
                  @click="handleSignOut"
                >
                  Sign Out
                </button>
              </template>

              <template v-else>
                <span class="small text-secondary">Guest Mode</span>
                <button
                  type="button"
                  class="btn btn-sm btn-warning fw-semibold text-dark"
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
      class="flex-grow-1 d-flex flex-column ms-main-container"
      :class="hideNavbar ? 'container-fluid py-3 px-3 px-md-4' : 'container-xl py-4 px-3'"
    >
      <RouterView />
    </main>
  </div>
</template>
