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
  <div class="d-flex flex-column gap-3">
    <div v-if="!isTeamLeague" class="ms-card p-4 text-light">
      <h2 class="h5 mb-1">Solo League Roster</h2>
      <p class="text-body-secondary small mb-0">
        Players compete individually in Solo Leagues. Signed-in players enroll automatically via League Auto-Enroll and appear in League Standings.
      </p>
    </div>

    <template v-else>
      <div v-if="error" class="alert alert-danger py-2 small mb-0">{{ error }}</div>
      <div v-if="success" class="alert alert-success py-2 small mb-0">{{ success }}</div>

      <div v-if="pendingArchiveTeam" class="alert alert-warning d-flex flex-wrap align-items-center justify-content-between gap-2 mb-0">
        <div class="small">
          <strong>Archive {{ pendingArchiveTeam.name }}?</strong>
          {{ archiveWarningMessage }}
        </div>
        <div class="d-flex gap-2">
          <button
            type="button"
            class="btn btn-danger btn-sm fw-semibold"
            :disabled="busy"
            @click="leaveTeam(pendingArchiveTeam, true)"
          >
            Leave &amp; Archive Team
          </button>
          <button
            type="button"
            class="btn btn-outline-light btn-sm"
            :disabled="busy"
            @click="pendingArchiveTeam = null; archiveWarningMessage = ''"
          >
            Cancel
          </button>
        </div>
      </div>

      <div v-if="!currentUserId" class="ms-card p-3 d-flex flex-wrap align-items-center justify-content-between gap-2">
        <div class="small text-light">
          Sign in to create a team, become a Captain, or join a team with a code.
        </div>
        <a
          :href="`/api/auth/login?returnUrl=${encodeURIComponent(`/leagues/${league.slug}`)}`"
          class="btn btn-warning btn-sm fw-semibold text-dark"
        >
          Sign in to create or join a team
        </a>
      </div>

      <div v-else class="ms-card p-3">
        <div class="row g-3">
          <div v-if="canCreateTeam" class="col-md-6">
            <label class="form-label small fw-semibold" for="create-league-team-name">Create a League Team</label>
            <form class="input-group input-group-sm" @submit.prevent="createTeam">
              <input
                id="create-league-team-name"
                v-model="newTeamName"
                type="text"
                maxlength="48"
                class="form-control bg-black text-light border-secondary"
                placeholder="Trivia Wizards"
                :disabled="busy"
              />
              <button type="submit" class="btn btn-warning fw-semibold" :disabled="busy || !newTeamName.trim()">
                Create Team
              </button>
            </form>
          </div>

          <div class="col-md-6">
            <label class="form-label small fw-semibold" for="join-league-team-code">Join Team by Code</label>
            <form class="input-group input-group-sm" @submit.prevent="joinTeam">
              <input
                id="join-league-team-code"
                v-model="joinCodeInput"
                type="text"
                maxlength="8"
                class="form-control bg-black text-light border-secondary text-uppercase"
                placeholder="Team join code"
                :disabled="busy"
              />
              <button type="submit" class="btn btn-outline-warning fw-semibold" :disabled="busy || joinCodeInput.trim().length < 4">
                Join Team
              </button>
            </form>
          </div>
        </div>
      </div>

      <div v-if="teams.length === 0" class="ms-card p-4 text-center text-body-secondary">
        No persistent teams yet. Create a team above to start building the League roster.
      </div>

      <div v-else class="row g-3">
        <div v-for="team in teams" :key="team.teamId" class="col-md-6">
          <div class="ms-card p-3 h-100 d-flex flex-column gap-2" :class="{ 'border-warning': myTeamId === team.teamId }">
            <div class="d-flex justify-content-between align-items-start gap-2">
              <div>
                <h3 class="h6 mb-0">
                  {{ team.name }}
                  <span v-if="team.isSoloEntity" class="badge bg-secondary ms-1">Solo</span>
                </h3>
                <div class="small text-body-secondary">
                  {{ team.members.length }} / {{ league.settings.maxTeamSize }} members
                </div>
              </div>
              <div v-if="team.joinCode" class="d-flex align-items-center gap-1">
                <code class="small px-2 py-1 rounded bg-black border border-secondary text-warning">{{ team.joinCode }}</code>
                <button type="button" class="btn btn-outline-secondary btn-sm py-0 px-2" @click="copyJoinCode(team)">
                  {{ copiedTeamId === team.teamId ? 'Copied' : 'Copy' }}
                </button>
              </div>
            </div>

            <ul class="list-group list-group-flush flex-grow-1">
              <li
                v-for="m in team.members"
                :key="m.userId"
                class="list-group-item bg-transparent border-secondary px-0 py-1 d-flex justify-content-between align-items-center small"
              >
                <span class="d-flex align-items-center gap-2">
                  <span>{{ m.displayName }}</span>
                  <span
                    v-if="props.regularUserLabels?.[m.userId]"
                    class="badge text-bg-info"
                  >
                    {{ props.regularUserLabels[m.userId] }}
                  </span>
                </span>
                <div class="d-flex align-items-center gap-2">
                  <button
                    v-if="m.role !== LeagueTeamRole.Captain && (isAdmin || (currentUserId && team.captainUserId === currentUserId))"
                    type="button"
                    class="btn btn-outline-warning btn-sm py-0 px-2"
                    :disabled="busy"
                    @click="makeCaptain(team, m.userId, m.displayName)"
                  >
                    Make Captain
                  </button>
                  <span class="badge" :class="m.role === LeagueTeamRole.Captain ? 'bg-warning text-dark' : 'bg-secondary'">
                    {{ m.role === LeagueTeamRole.Captain ? 'Captain' : 'Member' }}
                  </span>
                </div>
              </li>
              <li v-if="team.members.length === 0" class="list-group-item bg-transparent border-secondary px-0 py-1 small text-body-secondary">
                No active members
              </li>
            </ul>

            <div class="d-flex flex-wrap gap-2 pt-1">
              <button
                v-if="myTeamId === team.teamId"
                type="button"
                class="btn btn-outline-danger btn-sm"
                :disabled="busy"
                @click="leaveTeam(team, false)"
              >
                Leave Team
              </button>
              <button
                v-if="isAdmin"
                type="button"
                class="btn btn-outline-secondary btn-sm"
                :disabled="busy"
                @click="archiveTeam(team)"
              >
                Archive
              </button>
            </div>

            <div v-if="isAdmin" class="input-group input-group-sm pt-1">
              <input
                v-model="addMemberQuery"
                type="text"
                class="form-control bg-black text-light border-secondary"
                placeholder="Exact username/email to add"
                :disabled="busy"
              />
              <button
                type="button"
                class="btn btn-outline-light"
                :disabled="busy || !addMemberQuery.trim()"
                @click="adminAddMember(team.teamId)"
              >
                Add
              </button>
            </div>
          </div>
        </div>
      </div>
    </template>
  </div>
</template>
