<script setup lang="ts">
import { RouterView } from 'vue-router';
</script>

<template>
  <div class="min-vh-100 bg-dark text-light d-flex flex-column">
    <nav class="navbar navbar-dark border-bottom border-secondary px-3 py-2">
      <span class="navbar-brand fw-semibold mb-0">
        <i class="bi bi-music-note-beamed me-2 text-warning"></i>Musically
      </span>
      <span class="badge text-bg-secondary">Bootstrap Skeleton</span>
    </nav>
    <main class="flex-grow-1 d-flex align-items-center justify-content-center p-3">
      <RouterView />
    </main>
  </div>
</template>
