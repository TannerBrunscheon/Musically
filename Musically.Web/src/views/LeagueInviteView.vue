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
  <div class="w-full max-w-[34rem] mx-auto py-8 text-ink">
    <div class="ms-card p-4 text-center text-ink">
      <h1 class="text-xl font-bold mb-2">League Host Invite</h1>
      <p class="text-ink-muted text-xs mb-4">
        Accept this invite to join as an authorized Host for this Weekly League.
      </p>

      <div v-if="!token" class="ms-alert ms-alert-danger text-xs mb-3">Missing invite token.</div>
      <div v-if="error" class="ms-alert ms-alert-danger text-xs mb-3">{{ error }}</div>

      <div class="flex flex-col gap-2">
        <button type="button" class="ms-btn ms-btn-accent w-full" :disabled="busy || !token" @click="accept">
          {{ busy ? 'Accepting…' : 'Accept Host Invite' }}
        </button>
        <a :href="loginUrl" class="ms-btn ms-btn-sm ms-btn-outline-light w-full">Sign In / Sign Up First</a>
      </div>
    </div>
  </div>
</template>
