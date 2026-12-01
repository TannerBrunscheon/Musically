<script setup lang="ts">
import { onMounted, ref } from 'vue';

interface HealthResponse {
  status: string;
  service: string;
  database: string;
  timestampUtc: string;
}

const loading = ref(true);
const health = ref<HealthResponse | null>(null);
const errorMessage = ref<string | null>(null);

async function checkHealth(): Promise<void> {
  loading.value = true;
  errorMessage.value = null;

  try {
    const baseUrl = (import.meta.env.VITE_API_URL as string | undefined)?.replace(/\/+$/, '') ?? '';
    const response = await fetch(`${baseUrl}/api/health`);
    const payload = (await response.json()) as HealthResponse;
    health.value = payload;
    if (!response.ok) {
      errorMessage.value = `API returned HTTP ${response.status}`;
    }
  } catch (err) {
    errorMessage.value = err instanceof Error ? err.message : 'Unable to reach /api/health';
  } finally {
    loading.value = false;
  }
}

onMounted(() => {
  void checkHealth();
});
</script>

<template>
  <section class="card bg-body-tertiary text-dark shadow-sm" style="max-width: 34rem; width: 100%">
    <div class="card-body p-4">
      <h1 class="h4 fw-bold mb-2">Musically — Bootstrap Ready</h1>
      <p class="text-muted mb-4">
        Walking skeleton for the real-time, host-led musical trivia game. Architecture docs and
        implementation milestones live in <code>docs/</code>.
      </p>

      <div class="border rounded p-3 bg-light">
        <div class="d-flex justify-content-between align-items-center mb-2">
          <span class="fw-semibold">Backend Health Probe (<code>/api/health</code>)</span>
          <button class="btn btn-sm btn-outline-secondary" type="button" @click="checkHealth">
            Refresh
          </button>
        </div>

        <div v-if="loading" class="text-muted small">Checking API and PostgreSQL status...</div>
        <div v-else-if="health" class="small">
          <div><strong>Status:</strong> {{ health.status }}</div>
          <div><strong>Service:</strong> {{ health.service }}</div>
          <div><strong>Database:</strong> {{ health.database }}</div>
          <div class="text-muted mt-1">{{ health.timestampUtc }}</div>
        </div>
        <div v-if="errorMessage" class="alert alert-warning py-2 px-3 mt-2 mb-0 small">
          {{ errorMessage }}
        </div>
      </div>
    </div>
  </section>
</template>
