<script setup lang="ts">
import { onMounted, ref } from 'vue';
import { RouterLink, RouterView, useRoute } from 'vue-router';
import { gameHubClient } from '@/services/gameHubClient';
import { useAuthStore } from '@/stores/useAuthStore';

const route = useRoute();
const authStore = useAuthStore();
const navOpen = ref(false);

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
    <nav class="navbar navbar-expand-md navbar-dark ms-navbar sticky-top px-3 py-2">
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
          <ul class="navbar-nav me-auto mb-2 mb-md-0 gap-md-1">
            <li class="nav-item">
              <RouterLink class="nav-link" active-class="active text-warning fw-semibold" to="/" @click="closeNav">
                <i class="bi bi-house-door me-1"></i>Home
              </RouterLink>
            </li>
            <li class="nav-item">
              <RouterLink class="nav-link" active-class="active text-warning fw-semibold" to="/play" @click="closeNav">
                <i class="bi bi-controller me-1"></i>Play
              </RouterLink>
            </li>
            <li class="nav-item">
              <RouterLink class="nav-link" active-class="active text-warning fw-semibold" to="/host" @click="closeNav">
                <i class="bi bi-broadcast me-1"></i>Host
              </RouterLink>
            </li>
            <li class="nav-item">
              <RouterLink class="nav-link" active-class="active text-warning fw-semibold" to="/profile" @click="closeNav">
                <i class="bi bi-person-circle me-1"></i>Profile
              </RouterLink>
            </li>
          </ul>

          <div class="d-flex align-items-center gap-2 flex-wrap">
            <span v-if="!authStore.initialized && authStore.loading" class="badge text-bg-secondary">
              Checking session...
            </span>

            <template v-else-if="authStore.isAuthenticated">
              <RouterLink
                to="/profile"
                class="badge text-bg-dark border border-secondary text-decoration-none py-2 px-3 d-inline-flex align-items-center gap-2"
                @click="closeNav"
              >
                <i class="bi bi-patch-check-fill text-info"></i>
                <span>{{ authStore.displayName }}</span>
                <span v-if="authStore.isAdmin" class="badge text-bg-warning text-dark">Admin</span>
              </RouterLink>
              <button
                type="button"
                class="btn btn-sm btn-outline-light"
                :disabled="authStore.loading"
                @click="handleSignOut"
              >
                <i class="bi bi-box-arrow-right me-1"></i>Sign Out
              </button>
            </template>

            <template v-else>
              <span class="badge text-bg-dark border border-secondary-subtle py-2 px-2 text-secondary">
                Guest Mode
              </span>
              <button
                type="button"
                class="btn btn-sm btn-warning fw-semibold text-dark"
                @click="handleSignIn"
              >
                <i class="bi bi-box-arrow-in-right me-1"></i>Sign In
              </button>
            </template>
          </div>
        </div>
      </div>
    </nav>

    <main class="flex-grow-1 container-xl py-4 px-3 d-flex flex-column">
      <RouterView />
    </main>
  </div>
</template>
