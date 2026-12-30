<script setup lang="ts">
import { computed, onMounted, ref } from 'vue';
import { useRoute, useRouter } from 'vue-router';
import HostGameRulesPanel from '@/components/host/rules/HostGameRulesPanel.vue';
import LeagueHostsSection from '@/components/leagues/LeagueHostsSection.vue';
import LeagueSeasonsManageTab from '@/components/leagues/LeagueSeasonsManageTab.vue';
import LeagueSettingsForm from '@/components/leagues/LeagueSettingsForm.vue';
import { leaguesApi } from '@/services/leaguesApi';
import type { RoomOptionsDto, UpdateRoomOptionsInputDto } from '@/types/game';
import {
  type LeagueDetailDto,
  type LeagueHostInviteDto,
  type LeagueMemberDto,
  LeagueMemberRole,
  type LeagueSettingsDto,
} from '@/types/leagues';
import { handleTablistKeydown } from '@/utils/tablistKeys';

const MANAGE_TABS = ['settings', 'rules', 'hosts', 'seasons'] as const;

const route = useRoute();
const router = useRouter();
const slug = computed(() => String(route.params.slug ?? ''));
const league = ref<LeagueDetailDto | null>(null);
const draftName = ref('');
const draftSettings = ref<LeagueSettingsDto | null>(null);
const draftRules = ref<RoomOptionsDto | null>(null);
const members = ref<LeagueMemberDto[]>([]);
const invites = ref<LeagueHostInviteDto[]>([]);
const loading = ref(true);
const busy = ref(false);
const error = ref('');
const statusMessage = ref('');
const manageTab = ref<'settings' | 'rules' | 'hosts' | 'seasons'>('settings');

function handleManageTabKeydown(event: KeyboardEvent): void {
  handleTablistKeydown(event, MANAGE_TABS, manageTab.value, (next) => {
    manageTab.value = next;
  });
}

async function loadMembersAndInvites() {
  if (!league.value || league.value.currentUserRole !== LeagueMemberRole.Admin) return;
  const [m, i] = await Promise.all([
    leaguesApi.listMembers(slug.value),
    leaguesApi.listInvites(slug.value),
  ]);
  members.value = m;
  invites.value = i;
}

async function load() {
  loading.value = true;
  error.value = '';
  try {
    const loaded = await leaguesApi.getBySlug(slug.value);
    league.value = loaded;
    draftName.value = loaded.name;
    draftSettings.value = { ...loaded.settings };
    draftRules.value = { ...loaded.defaultRules };
    await loadMembersAndInvites();
  } catch (err) {
    error.value = err instanceof Error ? err.message : 'Unable to load league management.';
  } finally {
    loading.value = false;
  }
}

async function saveSettings() {
  if (!draftSettings.value) return;
  busy.value = true;
  error.value = '';
  statusMessage.value = '';
  try {
    league.value = await leaguesApi.updateSettings(slug.value, draftName.value, draftSettings.value);
    draftName.value = league.value.name;
    draftSettings.value = { ...league.value.settings };
    statusMessage.value = 'League settings saved.';
    if (route.query.setup === '1') {
      await router.push(`/leagues/${slug.value}`);
    }
  } catch (err) {
    error.value = err instanceof Error ? err.message : 'Failed to save settings.';
  } finally {
    busy.value = false;
  }
}

async function saveRules(patch: UpdateRoomOptionsInputDto) {
  if (!draftRules.value) return;
  busy.value = true;
  error.value = '';
  statusMessage.value = '';
  try {
    const merged: RoomOptionsDto = {
      ...draftRules.value,
      scoring: patch.scoring ?? draftRules.value.scoring,
      reveals: patch.reveals ?? draftRules.value.reveals,
      matching: patch.matching ?? draftRules.value.matching,
      pacing: patch.pacing ?? draftRules.value.pacing,
      raffles: patch.raffles ?? draftRules.value.raffles,
      theme: patch.theme ?? draftRules.value.theme,
      autoAdvanceEnabled: patch.autoAdvanceEnabled ?? draftRules.value.autoAdvanceEnabled,
      summaryDurationMs: patch.summaryDurationMs ?? draftRules.value.summaryDurationMs,
      scoreboardRevealIntervalMs: patch.scoreboardRevealIntervalMs ?? draftRules.value.scoreboardRevealIntervalMs,
    };
    league.value = await leaguesApi.updateDefaultRules(slug.value, merged);
    draftRules.value = { ...league.value.defaultRules };
    statusMessage.value = 'Default game rules saved.';
  } catch (err) {
    error.value = err instanceof Error ? err.message : 'Failed to save default rules.';
  } finally {
    busy.value = false;
  }
}

onMounted(load);
</script>

<template>
  <div class="w-full max-w-6xl mx-auto py-2 text-ink">
    <div class="flex items-center justify-between mb-4">
      <div>
        <h1 class="cp-poster text-4xl text-white mb-1">Manage League</h1>
        <RouterLink :to="`/leagues/${slug}`" class="text-xs text-accent no-underline hover:underline">
          &larr; Back to League
        </RouterLink>
      </div>
    </div>

    <div v-if="loading" class="text-ink-muted">Loading…</div>
    <div v-else-if="error && !league" class="ms-alert ms-alert-danger">{{ error }}</div>
    <div v-else-if="league && league.currentUserRole !== LeagueMemberRole.Admin" class="ms-alert ms-alert-warning">
      League Admin access is required to manage this League.
    </div>
    <div v-else-if="league && draftSettings && draftRules" class="flex flex-col gap-4">
      <div v-if="error" class="ms-alert ms-alert-danger py-2 text-xs mb-0">{{ error }}</div>
      <div v-if="statusMessage" class="ms-alert ms-alert-success py-2 text-xs mb-0">{{ statusMessage }}</div>

      <div
        class="ms-tab-bar ms-tabs-scroll"
        role="tablist"
        aria-label="Manage league sections"
        @keydown="handleManageTabKeydown"
      >
        <button
          type="button"
          role="tab"
          class="ms-tab-btn shrink-0"
          :class="{ 'ms-tab-btn--active': manageTab === 'settings' }"
          :aria-selected="manageTab === 'settings'"
          :tabindex="manageTab === 'settings' ? 0 : -1"
          @click="manageTab = 'settings'"
        >
          Settings
        </button>
        <button
          type="button"
          role="tab"
          class="ms-tab-btn shrink-0"
          :class="{ 'ms-tab-btn--active': manageTab === 'rules' }"
          :aria-selected="manageTab === 'rules'"
          :tabindex="manageTab === 'rules' ? 0 : -1"
          @click="manageTab = 'rules'"
        >
          Default Rules
        </button>
        <button
          type="button"
          role="tab"
          class="ms-tab-btn shrink-0"
          :class="{ 'ms-tab-btn--active': manageTab === 'hosts' }"
          :aria-selected="manageTab === 'hosts'"
          :tabindex="manageTab === 'hosts' ? 0 : -1"
          @click="manageTab = 'hosts'"
        >
          Hosts
        </button>
        <button
          type="button"
          role="tab"
          class="ms-tab-btn shrink-0"
          :class="{ 'ms-tab-btn--active': manageTab === 'seasons' }"
          :aria-selected="manageTab === 'seasons'"
          :tabindex="manageTab === 'seasons' ? 0 : -1"
          @click="manageTab = 'seasons'"
        >
          Seasons
        </button>
      </div>

      <LeagueSettingsForm
        v-if="manageTab === 'settings'"
        v-model:league-name="draftName"
        v-model="draftSettings"
        :saved-name="league.name"
        :saved-settings="league.settings"
        :busy="busy"
        @save="saveSettings"
      />

      <HostGameRulesPanel
        v-else-if="manageTab === 'rules'"
        v-model="draftRules"
        heading="League Default Game Rules"
        subtitle="Default rules pre-filled when starting a new match in this league."
        :busy="busy"
        :show-save-button="true"
        @save="saveRules"
      />

      <LeagueHostsSection
        v-else-if="manageTab === 'hosts'"
        :slug="league.slug"
        :owner-user-id="league.ownerUserId"
        :members="members"
        :invites="invites"
        @refresh="loadMembersAndInvites"
      />

      <LeagueSeasonsManageTab
        v-else
        :league="league"
        :draft-settings="draftSettings"
        @update:league="(val) => { league = val; draftSettings = { ...val.settings }; }"
        @update:seasons-enabled="(enabled) => { if (draftSettings) draftSettings = { ...draftSettings, seasonsEnabled: enabled }; }"
      />
    </div>
  </div>
</template>
