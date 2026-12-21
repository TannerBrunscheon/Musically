<script setup lang="ts">
import { computed, shallowRef } from 'vue';
import { CompetitionFormat, type MatchEventSettingsDto, type RoomTeamDto } from '@/types/game';

const props = withDefaults(
  defineProps<{
    matchSettings?: MatchEventSettingsDto | null;
    teams?: readonly RoomTeamDto[];
    myTeamId?: string | null;
    isLobby?: boolean;
    busy?: boolean;
    errorMessage?: string | null;
  }>(),
  {
    matchSettings: null,
    teams: () => [],
    myTeamId: null,
    isLobby: true,
    busy: false,
    errorMessage: null,
  },
);

const emit = defineEmits<{
  'create-team': [teamName: string];
  'join-team': [teamCode: string];
  'rename-team': [newTeamName: string];
  'leave-team': [];
}>();

const newTeamName = shallowRef('');
const joinCode = shallowRef('');
const renameInput = shallowRef('');

const isTeamsMode = computed(() => props.matchSettings?.competitionFormat === CompetitionFormat.Teams);
const canCreateTeam = computed(
  () => props.isLobby && Boolean(props.matchSettings?.allowTeamCreationInLobby ?? true),
);
const currentTeam = computed(
  () => props.teams.find((t) => t.teamId === props.myTeamId) ?? null,
);
const maxTeamSize = computed(() => props.matchSettings?.maxTeamSize ?? 6);

function handleCreate(): void {
  const trimmed = newTeamName.value.trim();
  if (!trimmed) {
    return;
  }
  emit('create-team', trimmed);
  newTeamName.value = '';
}

function handleJoin(): void {
  const code = joinCode.value.trim().toUpperCase();
  if (!code) {
    return;
  }
  emit('join-team', code);
  joinCode.value = '';
}

function handleRename(): void {
  const trimmed = renameInput.value.trim();
  if (!trimmed) {
    return;
  }
  emit('rename-team', trimmed);
  renameInput.value = '';
}
</script>

<template>
  <section v-if="isTeamsMode" class="ms-subcard p-3 text-start d-flex flex-column gap-3" data-testid="player-team-lobby-card">
    <div class="d-flex justify-content-between align-items-center flex-wrap gap-2">
      <div class="fw-semibold text-light small">
        <i class="bi bi-people-fill text-warning me-1"></i>Your Team
      </div>
      <span class="badge bg-dark border border-secondary text-secondary small">
        Max {{ maxTeamSize }} / team
      </span>
    </div>

    <div v-if="currentTeam" class="d-flex flex-column gap-2">
      <div class="d-flex justify-content-between align-items-center flex-wrap gap-2">
        <div>
          <div class="fw-bold text-light">{{ currentTeam.name }}</div>
          <div class="small text-secondary">
            Code:
            <span class="font-monospace fw-bold text-warning" data-testid="my-team-code">
              {{ currentTeam.teamCode }}
            </span>
            &middot; {{ currentTeam.memberCount }}/{{ maxTeamSize }} joined
          </div>
        </div>
        <button
          v-if="isLobby"
          type="button"
          class="btn btn-sm ms-btn-ghost"
          :disabled="busy"
          data-testid="leave-team-btn"
          @click="emit('leave-team')"
        >
          Leave Team
        </button>
      </div>
      <form v-if="isLobby" class="d-flex gap-2" @submit.prevent="handleRename">
        <input
          v-model="renameInput"
          type="text"
          maxlength="32"
          class="form-control form-control-sm bg-dark text-light border-secondary"
          placeholder="Rename team..."
          :disabled="busy"
          data-testid="rename-team-input"
        />
        <button
          type="submit"
          class="btn btn-sm ms-btn-ghost flex-shrink-0"
          :disabled="busy || !renameInput.trim()"
          data-testid="rename-team-btn"
        >
          Rename
        </button>
      </form>
    </div>

    <div v-else class="small text-secondary">
      Playing <strong>Solo</strong> unless you create or join a team below.
    </div>

    <div v-if="isLobby" class="row g-2">
      <form v-if="canCreateTeam" class="col-12 col-sm-6 d-flex gap-2" @submit.prevent="handleCreate">
        <input
          v-model="newTeamName"
          type="text"
          maxlength="32"
          class="form-control form-control-sm bg-dark text-light border-secondary"
          placeholder="New team name"
          :disabled="busy"
          data-testid="create-team-name-input"
        />
        <button
          type="submit"
          class="btn btn-sm btn-warning text-dark fw-semibold flex-shrink-0"
          :disabled="busy || !newTeamName.trim()"
          data-testid="create-team-btn"
        >
          Create
        </button>
      </form>

      <form class="col-12 col-sm-6 d-flex gap-2" @submit.prevent="handleJoin">
        <input
          v-model="joinCode"
          type="text"
          maxlength="4"
          class="form-control form-control-sm bg-dark text-light border-secondary text-uppercase font-monospace"
          placeholder="4-char code"
          :disabled="busy"
          data-testid="join-team-code-input"
        />
        <button
          type="submit"
          class="btn btn-sm ms-btn-ghost flex-shrink-0"
          :disabled="busy || joinCode.trim().length < 4"
          data-testid="join-team-btn"
        >
          Join
        </button>
      </form>
    </div>

    <div v-if="errorMessage" class="small text-danger">{{ errorMessage }}</div>
  </section>
</template>
