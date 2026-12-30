<script setup lang="ts">
import { Users } from '@lucide/vue';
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
  <section v-if="isTeamsMode" class="ms-subcard p-3 text-left flex flex-col gap-3" data-testid="player-team-lobby-card">
    <div class="flex justify-between items-center flex-wrap gap-2">
      <div class="font-semibold text-ink text-xs inline-flex items-center gap-1.5">
        <Users :size="14" class="text-accent" aria-hidden="true" />
        <span>Your Team</span>
      </div>
      <span class="ms-badge ms-badge-muted">
        Max {{ maxTeamSize }} / team
      </span>
    </div>

    <div v-if="currentTeam" class="flex flex-col gap-2">
      <div class="flex justify-between items-center flex-wrap gap-2">
        <div>
          <div class="font-bold text-ink">{{ currentTeam.name }}</div>
          <div class="text-xs text-ink-muted">
            Code:
            <span class="font-mono font-bold text-accent" data-testid="my-team-code">
              {{ currentTeam.teamCode }}
            </span>
            &middot; {{ currentTeam.memberCount }}/{{ maxTeamSize }} joined
          </div>
        </div>
        <button
          v-if="isLobby"
          type="button"
          class="ms-btn ms-btn-sm ms-btn-ghost"
          :disabled="busy"
          data-testid="leave-team-btn"
          @click="emit('leave-team')"
        >
          Leave Team
        </button>
      </div>
      <form v-if="isLobby" class="flex gap-2" @submit.prevent="handleRename">
        <input
          v-model="renameInput"
          type="text"
          maxlength="32"
          class="ms-input py-1 text-xs flex-1 min-w-0"
          placeholder="Rename team..."
          :disabled="busy"
          data-testid="rename-team-input"
        />
        <button
          type="submit"
          class="ms-btn ms-btn-sm ms-btn-ghost shrink-0"
          :disabled="busy || !renameInput.trim()"
          data-testid="rename-team-btn"
        >
          Rename
        </button>
      </form>
    </div>

    <div v-else class="text-xs text-ink-muted">
      Playing <strong>Solo</strong> unless you create or join a team below.
    </div>

    <div v-if="isLobby" class="grid grid-cols-1 sm:grid-cols-2 gap-2">
      <form v-if="canCreateTeam" class="flex gap-2" @submit.prevent="handleCreate">
        <input
          v-model="newTeamName"
          type="text"
          maxlength="32"
          class="ms-input py-1 text-xs flex-1 min-w-0"
          placeholder="New team name"
          :disabled="busy"
          data-testid="create-team-name-input"
        />
        <button
          type="submit"
          class="ms-btn ms-btn-sm ms-btn-accent shrink-0"
          :disabled="busy || !newTeamName.trim()"
          data-testid="create-team-btn"
        >
          Create
        </button>
      </form>

      <form class="flex gap-2" @submit.prevent="handleJoin">
        <input
          v-model="joinCode"
          type="text"
          maxlength="4"
          class="ms-input py-1 text-xs uppercase font-mono flex-1 min-w-0"
          placeholder="4-char code"
          :disabled="busy"
          data-testid="join-team-code-input"
        />
        <button
          type="submit"
          class="ms-btn ms-btn-sm ms-btn-ghost shrink-0"
          :disabled="busy || joinCode.trim().length < 4"
          data-testid="join-team-btn"
        >
          Join
        </button>
      </form>
    </div>

    <div v-if="errorMessage" class="text-xs text-danger">{{ errorMessage }}</div>
  </section>
</template>
