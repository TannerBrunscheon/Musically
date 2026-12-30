<script setup lang="ts">
import { computed, ref, watch } from 'vue';
import InfoTooltip from '@/components/shared/InfoTooltip.vue';
import SegmentedControl, { type SegmentedOption } from '@/components/shared/SegmentedControl.vue';
import UnsavedChangesBar from '@/components/shared/UnsavedChangesBar.vue';
import { CompetitionFormat } from '@/types/game';
import {
  type LeagueSettingsDto,
  RosterTransferPolicy,
  TeamRosterPolicy,
} from '@/types/leagues';

const props = withDefaults(
  defineProps<{
    leagueName: string;
    modelValue: LeagueSettingsDto;
    savedName?: string;
    savedSettings?: LeagueSettingsDto;
    busy?: boolean;
  }>(),
  {
    savedName: undefined,
    savedSettings: undefined,
    busy: false,
  },
);

const emit = defineEmits<{
  'update:leagueName': [value: string];
  'update:modelValue': [value: LeagueSettingsDto];
  save: [];
}>();

const FORMAT_OPTIONS: readonly SegmentedOption<CompetitionFormat>[] = [
  { value: CompetitionFormat.Solo, label: 'Solo League' },
  { value: CompetitionFormat.Teams, label: 'Team League' },
];

const ROSTER_POLICY_OPTIONS: readonly SegmentedOption<TeamRosterPolicy>[] = [
  { value: TeamRosterPolicy.CaptainsAndPlayers, label: 'Captains & Players' },
  { value: TeamRosterPolicy.AdminsOnly, label: 'Admins Only' },
];

const TRANSFER_POLICY_OPTIONS: readonly SegmentedOption<RosterTransferPolicy>[] = [
  { value: RosterTransferPolicy.Open, label: 'Open Transfers' },
  { value: RosterTransferPolicy.AdminApprovalRequired, label: 'Admin Approval' },
];

const baselineName = ref(props.savedName ?? props.leagueName);
const baselineSettings = ref<LeagueSettingsDto>({ ...(props.savedSettings ?? props.modelValue) });

watch(
  () => props.savedName,
  (next) => {
    if (next !== undefined) {
      baselineName.value = next;
    }
  },
);

watch(
  () => props.savedSettings,
  (next) => {
    if (next !== undefined) {
      baselineSettings.value = { ...next };
    }
  },
  { deep: true },
);

const dirtyChangeCount = computed(() => {
  let count = props.leagueName !== baselineName.value ? 1 : 0;
  const keys = Object.keys(props.modelValue) as (keyof LeagueSettingsDto)[];
  for (const key of keys) {
    if (props.modelValue[key] !== baselineSettings.value[key]) {
      count += 1;
    }
  }
  return count;
});

function patch(partial: Partial<LeagueSettingsDto>) {
  emit('update:modelValue', { ...props.modelValue, ...partial });
}

function discardChanges() {
  emit('update:leagueName', baselineName.value);
  emit('update:modelValue', { ...baselineSettings.value });
}

function handleSave() {
  if (props.busy || dirtyChangeCount.value === 0) {
    return;
  }
  emit('save');
}
</script>

<template>
  <form class="ms-card text-ink p-3.5 md:p-4 pb-6" @submit.prevent="handleSave">
    <div class="flex items-center justify-between mb-3">
      <h2 class="text-lg font-bold mb-0">League Settings</h2>
    </div>

    <div class="grid grid-cols-1 md:grid-cols-12 gap-3">
      <div class="md:col-span-6">
        <div class="mb-1">
          <label class="text-xs font-semibold" for="league-name-input">League Name</label>
        </div>
        <input
          id="league-name-input"
          class="ms-input ms-input-sm"
          type="text"
          maxlength="80"
          :value="leagueName"
          :disabled="busy"
          @input="emit('update:leagueName', ($event.target as HTMLInputElement).value)"
        />
      </div>

      <div class="md:col-span-6">
        <div class="inline-flex items-center mb-1">
          <span class="text-xs font-semibold">Competition Format</span>
          <InfoTooltip label="Competition Format" text="Solo Leagues track individual standings; Team Leagues track saved teams (including solo players as a team of 1)." />
        </div>
        <div>
          <SegmentedControl
            :model-value="modelValue.competitionFormat"
            :options="FORMAT_OPTIONS"
            ariaLabel="Competition Format"
            id-prefix="league-format"
            :disabled="busy"
            @update:model-value="patch({ competitionFormat: $event })"
          />
        </div>
      </div>

      <div class="md:col-span-6 inline-flex items-center gap-1">
        <label class="inline-flex items-center gap-2 text-xs cursor-pointer" for="league-auto-enroll">
          <input
            id="league-auto-enroll"
            class="ms-switch"
            type="checkbox"
            switch
            role="switch"
            :checked="modelValue.leagueAutoEnroll"
            :disabled="busy"
            @change="patch({ leagueAutoEnroll: ($event.target as HTMLInputElement).checked })"
          />
          <span>League Auto-Enroll</span>
        </label>
        <InfoTooltip label="League Auto-Enroll" text="Automatically enrolls walk-in players (Solo) or walk-in teams including teams of 1 (Team League) into the League Standings without invite approval." />
      </div>

      <div class="md:col-span-6 inline-flex items-center gap-1">
        <label class="inline-flex items-center gap-2 text-xs cursor-pointer" for="league-require-account">
          <input
            id="league-require-account"
            class="ms-switch"
            type="checkbox"
            switch
            role="switch"
            :checked="modelValue.requireRegisteredAccount"
            :disabled="busy"
            @change="patch({ requireRegisteredAccount: ($event.target as HTMLInputElement).checked })"
          />
          <span>Require Signed-In Account</span>
        </label>
        <InfoTooltip label="Require Signed-In Account" text="Requires players to sign in so scores and Regular badges stay linked to their account." />
      </div>
    </div>

    <template v-if="modelValue.competitionFormat === CompetitionFormat.Teams">
      <hr class="border-white/10 my-3" />

      <h3 class="text-sm font-bold mb-2">Format Rules (Team League)</h3>
      <div class="grid grid-cols-1 md:grid-cols-12 gap-3">
        <div class="md:col-span-4">
          <div class="inline-flex items-center mb-1">
            <span class="text-xs font-semibold">Team Roster Policy</span>
            <InfoTooltip label="Team Roster Policy" text="Controls whether only League Admins or players/captains can create teams and invite teammates." />
          </div>
          <div>
            <SegmentedControl
              :model-value="modelValue.teamRosterPolicy"
              :options="ROSTER_POLICY_OPTIONS"
              ariaLabel="Team Roster Policy"
              id-prefix="league-roster-policy"
              :disabled="busy"
              @update:model-value="patch({ teamRosterPolicy: $event })"
            />
          </div>
        </div>

        <div class="md:col-span-5">
          <div class="inline-flex items-center mb-1">
            <span class="text-xs font-semibold">Roster Transfer Policy</span>
            <InfoTooltip label="Roster Transfer Policy" text="Players can always leave a team; this controls whether switching into another team is open or requires Admin approval." />
          </div>
          <div>
            <SegmentedControl
              :model-value="modelValue.rosterTransferPolicy"
              :options="TRANSFER_POLICY_OPTIONS"
              ariaLabel="Roster Transfer Policy"
              id-prefix="league-transfer-policy"
              :disabled="busy"
              @update:model-value="patch({ rosterTransferPolicy: $event })"
            />
          </div>
        </div>

        <div class="md:col-span-3">
          <div class="inline-flex items-center mb-1">
            <label class="text-xs font-semibold" for="league-max-team-size">Max Team Size</label>
            <InfoTooltip label="Max Team Size" text="Maximum number of active members allowed on a single team (2 to 12)." />
          </div>
          <input
            id="league-max-team-size"
            class="ms-input ms-input-sm"
            type="number"
            min="2"
            max="12"
            :value="modelValue.maxTeamSize"
            :disabled="busy"
            @input="patch({ maxTeamSize: Number(($event.target as HTMLInputElement).value) })"
          />
        </div>

        <div class="md:col-span-4 inline-flex items-center gap-1">
          <label class="inline-flex items-center gap-2 text-xs cursor-pointer" for="league-walkin-teams">
            <input
              id="league-walkin-teams"
              class="ms-switch"
              type="checkbox"
              switch
              role="switch"
              :checked="modelValue.allowWalkInTeams"
              :disabled="busy"
              @change="patch({ allowWalkInTeams: ($event.target as HTMLInputElement).checked })"
            />
            <span>Allow Walk-In Teams</span>
          </label>
          <InfoTooltip label="Allow Walk-In Teams" text="Lets players create a new team inside a League Match lobby on game night." />
        </div>

        <div class="md:col-span-4 inline-flex items-center gap-1">
          <label class="inline-flex items-center gap-2 text-xs cursor-pointer" for="league-solo-in-team">
            <input
              id="league-solo-in-team"
              class="ms-switch"
              type="checkbox"
              switch
              role="switch"
              :checked="modelValue.allowSoloInTeamLeague"
              :disabled="busy"
              @change="patch({ allowSoloInTeamLeague: ($event.target as HTMLInputElement).checked })"
            />
            <span>Allow Solo in Team League</span>
          </label>
          <InfoTooltip label="Allow Solo in Team League" text="Allows drop-ins or rostered members ('Play Solo Tonight') to compete as a team of 1 without leaving their saved team." />
        </div>

        <div class="md:col-span-4 inline-flex items-center gap-1">
          <label class="inline-flex items-center gap-2 text-xs cursor-pointer" for="league-allow-subs">
            <input
              id="league-allow-subs"
              class="ms-switch"
              type="checkbox"
              switch
              role="switch"
              :checked="modelValue.allowSubs"
              :disabled="busy"
              @change="patch({ allowSubs: ($event.target as HTMLInputElement).checked })"
            />
            <span>Allow Subs</span>
          </label>
          <InfoTooltip label="Allow Subs" text="Lets non-roster substitutes join a registered team for one match using the team code." />
        </div>
      </div>
    </template>

    <hr class="border-white/10 my-3" />

    <h3 class="text-sm font-bold mb-2">Regular Badge Rules</h3>
    <div class="grid grid-cols-1 md:grid-cols-12 gap-3 items-end">
      <div class="md:col-span-4 inline-flex items-center gap-1 mb-1">
        <label class="inline-flex items-center gap-2 text-xs cursor-pointer" for="league-regulars-enabled">
          <input
            id="league-regulars-enabled"
            class="ms-switch"
            type="checkbox"
            switch
            role="switch"
            :checked="modelValue.regularsEnabled"
            :disabled="busy"
            @change="patch({ regularsEnabled: ($event.target as HTMLInputElement).checked })"
          />
          <span>Enable Regular Badges</span>
        </label>
        <InfoTooltip label="Enable Regular Badges" text="Awards a badge to players and teams who attend at least the threshold percent of recent League matches." />
      </div>

      <template v-if="modelValue.regularsEnabled">
        <div class="md:col-span-4">
          <div class="inline-flex items-center mb-1">
            <label class="text-xs font-semibold" for="league-regular-label">Badge Label</label>
            <InfoTooltip label="Badge Label" text="Display label shown next to qualifying players (for example Regular or VIP)." />
          </div>
          <input
            id="league-regular-label"
            class="ms-input ms-input-sm"
            type="text"
            maxlength="24"
            :value="modelValue.regularDisplayLabel"
            :disabled="busy"
            @input="patch({ regularDisplayLabel: ($event.target as HTMLInputElement).value })"
          />
        </div>

        <div class="md:col-span-2">
          <div class="inline-flex items-center mb-1">
            <label class="text-xs font-semibold" for="league-regular-percent">Threshold %</label>
            <InfoTooltip label="Threshold %" text="Minimum attendance percentage over the recent match window (default 40%)." />
          </div>
          <input
            id="league-regular-percent"
            class="ms-input ms-input-sm"
            type="number"
            min="1"
            max="100"
            :value="modelValue.regularPercent"
            :disabled="busy"
            @input="patch({ regularPercent: Number(($event.target as HTMLInputElement).value) })"
          />
        </div>

        <div class="md:col-span-2">
          <div class="inline-flex items-center mb-1">
            <label class="text-xs font-semibold" for="league-regular-window">Window Games</label>
            <InfoTooltip label="Window Games" text="How many recent completed League matches count toward the badge. If fewer matches have finished so far, all of them are used." />
          </div>
          <input
            id="league-regular-window"
            class="ms-input ms-input-sm"
            type="number"
            min="1"
            max="50"
            :value="modelValue.regularWindowSize"
            :disabled="busy"
            @input="patch({ regularWindowSize: Number(($event.target as HTMLInputElement).value) })"
          />
        </div>

        <div class="md:col-span-6 inline-flex items-center gap-1">
          <label class="inline-flex items-center gap-2 text-xs cursor-pointer" for="league-regular-exhibition">
            <input
              id="league-regular-exhibition"
              class="ms-switch"
              type="checkbox"
              switch
              role="switch"
              :checked="modelValue.regularCountExhibitionGames"
              :disabled="busy"
              @change="patch({ regularCountExhibitionGames: ($event.target as HTMLInputElement).checked })"
            />
            <span>Count Exhibition Games</span>
          </label>
          <InfoTooltip label="Count Exhibition Games" text="Count exhibition/unranked matches toward Regular attendance." />
        </div>

        <div class="md:col-span-6 inline-flex items-center gap-1">
          <label class="inline-flex items-center gap-2 text-xs cursor-pointer" for="league-regular-stage">
            <input
              id="league-regular-stage"
              class="ms-switch"
              type="checkbox"
              switch
              role="switch"
              :checked="modelValue.showRegularOnStage"
              :disabled="busy"
              @change="patch({ showRegularOnStage: ($event.target as HTMLInputElement).checked })"
            />
            <span>Show Badge on Stage</span>
          </label>
          <InfoTooltip label="Show Badge on Stage" text="Displays the Regular badge next to qualifying players on the public Stage display." />
        </div>
      </template>
    </div>

    <UnsavedChangesBar
      :change-count="dirtyChangeCount"
      :busy="busy"
      aria-label="Unsaved league settings changes"
      @discard="discardChanges"
      @save="handleSave"
    />
  </form>
</template>
