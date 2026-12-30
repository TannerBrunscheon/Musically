<script setup lang="ts">
import { computed, ref } from 'vue';
import { leaguesApi } from '@/services/leaguesApi';
import { CompetitionFormat } from '@/types/game';
import {
  type LeagueDetailDto,
  LeagueMemberRole,
  type LeagueTeamDto,
  LeagueTeamRole,
  TeamRosterPolicy,
} from '@/types/leagues';

const props = defineProps<{
  league: LeagueDetailDto;
  teams: LeagueTeamDto[];
  currentUserId: string | null;
  regularUserLabels?: Record<string, string>;
}>();

const emit = defineEmits<{
  refresh: [];
}>();

const newTeamName = ref('');
const joinCodeInput = ref('');
const addMemberQuery = ref('');
const pendingArchiveTeam = ref<LeagueTeamDto | null>(null);
const archiveWarningMessage = ref('');
const busy = ref(false);
const error = ref('');
const success = ref('');
const copiedTeamId = ref<string | null>(null);

const isTeamLeague = computed(() => props.league.settings.competitionFormat === CompetitionFormat.Teams);
const isAdmin = computed(() => props.league.currentUserRole === LeagueMemberRole.Admin);
const canCreateTeam = computed(
  () => isAdmin.value || props.league.settings.teamRosterPolicy === TeamRosterPolicy.CaptainsAndPlayers,
);

const myTeamId = computed(() => {
  if (!props.currentUserId) return null;
  const found = props.teams.find((t) => t.members.some((m) => m.userId === props.currentUserId));
  return found?.teamId ?? null;
});

async function createTeam() {
  if (!newTeamName.value.trim()) return;
  busy.value = true;
  error.value = '';
  success.value = '';
  try {
    await leaguesApi.createTeam(props.league.slug, newTeamName.value.trim(), true);
    newTeamName.value = '';
    success.value = 'Team created.';
    emit('refresh');
  } catch (err) {
    error.value = err instanceof Error ? err.message : 'Failed to create team.';
  } finally {
    busy.value = false;
  }
}

async function joinTeam() {
  if (!joinCodeInput.value.trim()) return;
  busy.value = true;
  error.value = '';
  success.value = '';
  try {
    const joined = await leaguesApi.joinTeam(props.league.slug, joinCodeInput.value.trim());
    joinCodeInput.value = '';
    success.value = `Joined ${joined.name}.`;
    emit('refresh');
  } catch (err) {
    error.value = err instanceof Error ? err.message : 'Could not join team.';
  } finally {
    busy.value = false;
  }
}

async function leaveTeam(team: LeagueTeamDto, confirmArchive = false) {
  busy.value = true;
  error.value = '';
  success.value = '';
  try {
    const res = await leaguesApi.leaveTeam(props.league.slug, team.teamId, confirmArchive);
    if (res.ok) {
      pendingArchiveTeam.value = null;
      archiveWarningMessage.value = '';
      success.value = res.result.teamArchived
        ? `Left ${team.name}. The team has been archived with its points preserved.`
        : `Left ${team.name}.`;
      emit('refresh');
    } else if (res.needsConfirmArchive) {
      pendingArchiveTeam.value = team;
      archiveWarningMessage.value = res.message;
    } else {
      error.value = res.message;
    }
  } finally {
    busy.value = false;
  }
}

async function adminAddMember(teamId: string) {
  const query = addMemberQuery.value.trim();
  if (!query) return;
  busy.value = true;
  error.value = '';
  success.value = '';
  try {
    const found = await leaguesApi.lookupUserExact(props.league.slug, query);
    await leaguesApi.addTeamMember(props.league.slug, teamId, found.userId, LeagueTeamRole.Member);
    addMemberQuery.value = '';
    success.value = `Added ${found.displayName} to team.`;
    emit('refresh');
  } catch (err) {
    error.value = err instanceof Error ? err.message : 'Could not add member.';
  } finally {
    busy.value = false;
  }
}

async function archiveTeam(team: LeagueTeamDto) {
  busy.value = true;
  error.value = '';
  try {
    await leaguesApi.archiveTeam(props.league.slug, team.teamId, true);
    success.value = `Archived ${team.name}.`;
    emit('refresh');
  } catch (err) {
    error.value = err instanceof Error ? err.message : 'Could not archive team.';
  } finally {
    busy.value = false;
  }
}

async function makeCaptain(team: LeagueTeamDto, userId: string, displayName: string) {
  busy.value = true;
  error.value = '';
  success.value = '';
  try {
    await leaguesApi.transferCaptain(props.league.slug, team.teamId, userId);
    success.value = `${displayName} is now Captain of ${team.name}.`;
    emit('refresh');
  } catch (err) {
    error.value = err instanceof Error ? err.message : 'Could not transfer Captain.';
  } finally {
    busy.value = false;
  }
}

async function copyJoinCode(team: LeagueTeamDto) {
  if (!team.joinCode || typeof navigator === 'undefined') return;
  await navigator.clipboard.writeText(team.joinCode);
  copiedTeamId.value = team.teamId;
}
</script>

<template>
  <div class="flex flex-col gap-3">
    <div v-if="!isTeamLeague" class="ms-card p-4 text-ink">
      <h2 class="text-lg font-bold mb-1">Solo League Roster</h2>
      <p class="text-ink-muted text-xs mb-0">
        Players compete individually in Solo Leagues. Signed-in players enroll automatically via League Auto-Enroll and appear in League Standings.
      </p>
    </div>

    <template v-else>
      <div v-if="error" class="ms-alert ms-alert-danger py-2 text-xs mb-0">{{ error }}</div>
      <div v-if="success" class="ms-alert ms-alert-success py-2 text-xs mb-0">{{ success }}</div>

      <div v-if="pendingArchiveTeam" class="ms-alert ms-alert-warning flex flex-wrap items-center justify-between gap-2 mb-0">
        <div class="text-xs">
          <strong>Archive {{ pendingArchiveTeam.name }}?</strong>
          {{ archiveWarningMessage }}
        </div>
        <div class="flex gap-2">
          <button
            type="button"
            class="ms-btn ms-btn-sm ms-btn-danger"
            :disabled="busy"
            @click="leaveTeam(pendingArchiveTeam, true)"
          >
            Leave &amp; Archive Team
          </button>
          <button
            type="button"
            class="ms-btn ms-btn-sm ms-btn-outline-light"
            :disabled="busy"
            @click="pendingArchiveTeam = null; archiveWarningMessage = ''"
          >
            Cancel
          </button>
        </div>
      </div>

      <div v-if="!currentUserId" class="ms-card p-3 flex flex-wrap items-center justify-between gap-2">
        <div class="text-xs text-ink">
          Sign in to create a team, become a Captain, or join a team with a code.
        </div>
        <a
          :href="`/api/auth/login?returnUrl=${encodeURIComponent(`/leagues/${league.slug}`)}`"
          class="ms-btn ms-btn-sm ms-btn-accent"
        >
          Sign in to create or join a team
        </a>
      </div>

      <div v-else class="ms-card p-3">
        <div class="grid grid-cols-1 md:grid-cols-2 gap-3">
          <div v-if="canCreateTeam">
            <label class="block text-xs font-semibold mb-1" for="create-league-team-name">Create a League Team</label>
            <form class="flex items-stretch" @submit.prevent="createTeam">
              <input
                id="create-league-team-name"
                v-model="newTeamName"
                type="text"
                maxlength="48"
                class="ms-input ms-input-sm rounded-r-none border-r-0 flex-1 min-w-0"
                placeholder="Trivia Wizards"
                :disabled="busy"
              />
              <button type="submit" class="ms-btn ms-btn-sm ms-btn-accent rounded-l-none shrink-0" :disabled="busy || !newTeamName.trim()">
                Create Team
              </button>
            </form>
          </div>

          <div>
            <label class="block text-xs font-semibold mb-1" for="join-league-team-code">Join Team by Code</label>
            <form class="flex items-stretch" @submit.prevent="joinTeam">
              <input
                id="join-league-team-code"
                v-model="joinCodeInput"
                type="text"
                maxlength="8"
                class="ms-input ms-input-sm rounded-r-none border-r-0 flex-1 min-w-0 uppercase"
                placeholder="Team join code"
                :disabled="busy"
              />
              <button type="submit" class="ms-btn ms-btn-sm ms-btn-outline-accent rounded-l-none shrink-0" :disabled="busy || joinCodeInput.trim().length < 4">
                Join Team
              </button>
            </form>
          </div>
        </div>
      </div>

      <div v-if="teams.length === 0" class="ms-card p-4 text-center text-ink-muted">
        No persistent teams yet. Create a team above to start building the League roster.
      </div>

      <div v-else class="grid grid-cols-1 md:grid-cols-2 gap-3">
        <div
          v-for="team in teams"
          :key="team.teamId"
          class="ms-card p-3 h-full flex flex-col gap-2"
          :class="{ 'border-accent': myTeamId === team.teamId }"
        >
          <div class="flex justify-between items-start gap-2">
            <div>
              <h3 class="text-sm font-bold mb-0 flex items-center gap-1.5">
                <span>{{ team.name }}</span>
                <span v-if="team.isSoloEntity" class="ms-badge ms-badge-muted">Solo</span>
              </h3>
              <div class="text-xs text-ink-muted">
                {{ team.members.length }} / {{ league.settings.maxTeamSize }} members
              </div>
            </div>
            <div v-if="team.joinCode" class="flex items-center gap-1">
              <code class="text-xs font-mono px-2 py-0.5 rounded bg-canvas border border-white/15 text-accent">{{ team.joinCode }}</code>
              <button type="button" class="ms-btn ms-btn-sm ms-btn-ghost py-0.5 px-2 text-xs" @click="copyJoinCode(team)">
                {{ copiedTeamId === team.teamId ? 'Copied' : 'Copy' }}
              </button>
            </div>
          </div>

          <ul class="list-none m-0 p-0 divide-y divide-white/10 flex-1">
            <li
              v-for="m in team.members"
              :key="m.userId"
              class="py-1.5 flex justify-between items-center gap-2 text-xs"
            >
              <span class="flex items-center gap-2 min-w-0">
                <span class="truncate">{{ m.displayName }}</span>
                <span
                  v-if="props.regularUserLabels?.[m.userId]"
                  class="ms-badge ms-badge-info"
                >
                  {{ props.regularUserLabels[m.userId] }}
                </span>
              </span>
              <div class="flex items-center gap-2 shrink-0">
                <button
                  v-if="m.role !== LeagueTeamRole.Captain && (isAdmin || (currentUserId && team.captainUserId === currentUserId))"
                  type="button"
                  class="ms-btn ms-btn-sm ms-btn-outline-accent py-0.5 px-2 text-xs"
                  :disabled="busy"
                  @click="makeCaptain(team, m.userId, m.displayName)"
                >
                  Make Captain
                </button>
                <span class="ms-badge" :class="m.role === LeagueTeamRole.Captain ? 'ms-badge-accent' : 'ms-badge-muted'">
                  {{ m.role === LeagueTeamRole.Captain ? 'Captain' : 'Member' }}
                </span>
              </div>
            </li>
            <li v-if="team.members.length === 0" class="py-1.5 text-xs text-ink-muted">
              No active members
            </li>
          </ul>

          <div class="flex flex-wrap gap-2 pt-1">
            <button
              v-if="myTeamId === team.teamId"
              type="button"
              class="ms-btn ms-btn-sm ms-btn-outline-danger"
              :disabled="busy"
              @click="leaveTeam(team, false)"
            >
              Leave Team
            </button>
            <button
              v-if="isAdmin"
              type="button"
              class="ms-btn ms-btn-sm ms-btn-ghost"
              :disabled="busy"
              @click="archiveTeam(team)"
            >
              Archive
            </button>
          </div>

          <div v-if="isAdmin" class="flex items-stretch pt-1">
            <input
              v-model="addMemberQuery"
              type="text"
              class="ms-input ms-input-sm rounded-r-none border-r-0 flex-1 min-w-0"
              placeholder="Exact username/email to add"
              :disabled="busy"
            />
            <button
              type="button"
              class="ms-btn ms-btn-sm ms-btn-outline-light rounded-l-none shrink-0"
              :disabled="busy || !addMemberQuery.trim()"
              @click="adminAddMember(team.teamId)"
            >
              Add
            </button>
          </div>
        </div>
      </div>
    </template>
  </div>
</template>
