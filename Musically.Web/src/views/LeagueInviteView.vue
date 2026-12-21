<script setup lang="ts">
import { computed, ref } from 'vue';
import { useRoute, useRouter } from 'vue-router';
import { leaguesApi } from '@/services/leaguesApi';

const route = useRoute();
const router = useRouter();
const token = computed(() => String(route.query.token ?? ''));
const busy = ref(false);
const error = ref('');

async function accept() {
  if (!token.value) return;
  busy.value = true;
  error.value = '';
  try {
    const result = await leaguesApi.acceptInvite(token.value);
    await router.push(`/leagues/${result.leagueSlug}`);
  } catch (err) {
    error.value = err instanceof Error ? err.message : 'Unable to accept invite. Make sure you are signed in.';
  } finally {
    busy.value = false;
  }
}

const loginUrl = computed(() => `/api/auth/login?returnUrl=${encodeURIComponent(route.fullPath)}`);
</script>

<template>
  <main class="container py-5 text-light" style="max-width: 34rem;">
    <div class="ms-card p-4 text-center text-light">
      <h1 class="h4 mb-2">League Host Invite</h1>
      <p class="text-light opacity-75 small mb-4">
        Accept this invite to join as an authorized Host for this Weekly League.
      </p>

      <div v-if="!token" class="alert alert-danger small">Missing invite token.</div>
      <div v-if="error" class="alert alert-danger small">{{ error }}</div>

      <div class="d-flex flex-column gap-2">
        <button type="button" class="btn btn-warning fw-semibold" :disabled="busy || !token" @click="accept">
          {{ busy ? 'Accepting…' : 'Accept Host Invite' }}
        </button>
        <a :href="loginUrl" class="btn btn-outline-light btn-sm">Sign In / Sign Up First</a>
      </div>
    </div>
  </main>
</template>
