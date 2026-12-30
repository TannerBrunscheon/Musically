<script setup lang="ts">
import InfoTooltip from '@/components/shared/InfoTooltip.vue';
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
    busy?: boolean;
  }>(),
  {
    busy: false,
  },
);

const emit = defineEmits<{
  'update:leagueName': [value: string];
  'update:modelValue': [value: LeagueSettingsDto];
  save: [];
}>();

function patch(partial: Partial<LeagueSettingsDto>) {
  emit('update:modelValue', { ...props.modelValue, ...partial });
}
</script>

<template>
  <form class="ms-card text-ink p-3.5 md:p-4" @submit.prevent="emit('save')">
    <div class="flex items-center justify-between mb-3">
      <h2 class="text-lg font-bold mb-0">League Settings</h2>
      <button type="submit" class="ms-btn ms-btn-sm ms-btn-accent" :disabled="busy">
        {{ busy ? 'Saving…' : 'Save Settings' }}
      </button>
    </div>

    <div class="grid grid-cols-1 md:grid-cols-12 gap-3">
      <div class="md:col-span-6">
        <label class="inline-flex items-center text-xs font-semibold mb-1" for="league-name-input">
          League Name
          <InfoTooltip text="Display name shown on the League hub, standings page, and League Match banner." />
        </label>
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
        <label class="inline-flex items-center text-xs font-semibold mb-1" for="league-format-select">
          Competition Format
          <InfoTooltip text="Solo Leagues track individual standings; Team Leagues track persistent teams (including solo players as a team of 1)." />
        </label>
        <select
          id="league-format-select"
          class="ms-select ms-select-sm"
          :value="modelValue.competitionFormat"
          :disabled="busy"
          @change="patch({ competitionFormat: Number(($event.target as HTMLSelectElement).value) as CompetitionFormat })"
        >
          <option :value="CompetitionFormat.Solo">Solo League</option>
          <option :value="CompetitionFormat.Teams">Team League</option>
        </select>
      </div>

      <div class="md:col-span-6">
        <label class="inline-flex items-center gap-2 text-xs cursor-pointer" for="league-auto-enroll">
          <input
            id="league-auto-enroll"
            class="ms-checkbox"
            type="checkbox"
            :checked="modelValue.leagueAutoEnroll"
            :disabled="busy"
            @change="patch({ leagueAutoEnroll: ($event.target as HTMLInputElement).checked })"
          />
          <span class="inline-flex items-center">
            League Auto-Enroll
            <InfoTooltip text="Automatically enrolls walk-in players (Solo) or walk-in teams including teams of 1 (Team League) into the League Standings without invite approval." />
          </span>
        </label>
      </div>

      <div class="md:col-span-6">
        <label class="inline-flex items-center gap-2 text-xs cursor-pointer" for="league-require-account">
          <input
            id="league-require-account"
            class="ms-checkbox"
            type="checkbox"
            :checked="modelValue.requireRegisteredAccount"
            :disabled="busy"
            @change="patch({ requireRegisteredAccount: ($event.target as HTMLInputElement).checked })"
          />
          <span class="inline-flex items-center">
            Require Signed-In Account
            <InfoTooltip text="Requires players to sign in so League Standings and Regular badge attribution are never lost." />
          </span>
        </label>
      </div>
    </div>

    <template v-if="modelValue.competitionFormat === CompetitionFormat.Teams">
      <hr class="border-white/10 my-3" />

      <h3 class="text-sm font-bold mb-2">Format Rules (Team League)</h3>
      <div class="grid grid-cols-1 md:grid-cols-12 gap-3">
        <div class="md:col-span-4">
          <label class="inline-flex items-center text-xs font-semibold mb-1" for="league-roster-policy">
            Team Roster Policy
            <InfoTooltip text="Controls whether only League Admins or players/captains can create teams and invite teammates." />
          </label>
          <select
            id="league-roster-policy"
            class="ms-select ms-select-sm"
            :value="modelValue.teamRosterPolicy"
            :disabled="busy"
            @change="patch({ teamRosterPolicy: Number(($event.target as HTMLSelectElement).value) as TeamRosterPolicy })"
          >
            <option :value="TeamRosterPolicy.CaptainsAndPlayers">Captains &amp; Players</option>
            <option :value="TeamRosterPolicy.AdminsOnly">Admins Only</option>
          </select>
        </div>

        <div class="md:col-span-4">
          <label class="inline-flex items-center text-xs font-semibold mb-1" for="league-transfer-policy">
            Roster Transfer Policy
            <InfoTooltip text="Players can always leave a team; this controls whether switching into another team is open or requires Admin approval." />
          </label>
          <select
            id="league-transfer-policy"
            class="ms-select ms-select-sm"
            :value="modelValue.rosterTransferPolicy"
            :disabled="busy"
            @change="patch({ rosterTransferPolicy: Number(($event.target as HTMLSelectElement).value) as RosterTransferPolicy })"
          >
            <option :value="RosterTransferPolicy.Open">Open Transfers</option>
            <option :value="RosterTransferPolicy.AdminApprovalRequired">Admin Approval Required</option>
          </select>
        </div>

        <div class="md:col-span-4">
          <label class="inline-flex items-center text-xs font-semibold mb-1" for="league-max-team-size">
            Max Team Size
            <InfoTooltip text="Maximum number of active members allowed on a single team (2 to 12)." />
          </label>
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

        <div class="md:col-span-4">
          <label class="inline-flex items-center gap-2 text-xs cursor-pointer" for="league-walkin-teams">
            <input
              id="league-walkin-teams"
              class="ms-checkbox"
              type="checkbox"
              :checked="modelValue.allowWalkInTeams"
              :disabled="busy"
              @change="patch({ allowWalkInTeams: ($event.target as HTMLInputElement).checked })"
            />
            <span class="inline-flex items-center">
              Allow Walk-In Teams
              <InfoTooltip text="Lets players create a new team inside a League Match lobby on game night." />
            </span>
          </label>
        </div>

        <div class="md:col-span-4">
          <label class="inline-flex items-center gap-2 text-xs cursor-pointer" for="league-solo-in-team">
            <input
              id="league-solo-in-team"
              class="ms-checkbox"
              type="checkbox"
              :checked="modelValue.allowSoloInTeamLeague"
              :disabled="busy"
              @change="patch({ allowSoloInTeamLeague: ($event.target as HTMLInputElement).checked })"
            />
            <span class="inline-flex items-center">
              Allow Solo in Team League
              <InfoTooltip text="Allows drop-ins or rostered members ('Play Solo Tonight') to compete as a team of 1 without leaving their persistent team." />
            </span>
          </label>
        </div>

        <div class="md:col-span-4">
          <label class="inline-flex items-center gap-2 text-xs cursor-pointer" for="league-allow-subs">
            <input
              id="league-allow-subs"
              class="ms-checkbox"
              type="checkbox"
              :checked="modelValue.allowSubs"
              :disabled="busy"
              @change="patch({ allowSubs: ($event.target as HTMLInputElement).checked })"
            />
            <span class="inline-flex items-center">
              Allow Subs
              <InfoTooltip text="Lets non-roster substitutes join a registered team for one match using the team code." />
            </span>
          </label>
        </div>
      </div>
    </template>

    <hr class="border-white/10 my-3" />

    <h3 class="text-sm font-bold mb-2">Regular Badge Rules</h3>
    <div class="grid grid-cols-1 md:grid-cols-12 gap-3 items-end">
      <div class="md:col-span-4">
        <label class="inline-flex items-center gap-2 text-xs cursor-pointer mb-1" for="league-regulars-enabled">
          <input
            id="league-regulars-enabled"
            class="ms-checkbox"
            type="checkbox"
            :checked="modelValue.regularsEnabled"
            :disabled="busy"
            @change="patch({ regularsEnabled: ($event.target as HTMLInputElement).checked })"
          />
          <span class="inline-flex items-center">
            Enable Regular Badges
            <InfoTooltip text="Awards a badge to players and teams who attend at least the threshold percent of recent League matches." />
          </span>
        </label>
      </div>

      <div class="md:col-span-4">
        <label class="inline-flex items-center text-xs font-semibold mb-1" for="league-regular-label">
          Badge Label
          <InfoTooltip text="Display label shown next to qualifying players (for example Regular or VIP)." />
        </label>
        <input
          id="league-regular-label"
          class="ms-input ms-input-sm"
          type="text"
          maxlength="24"
          :value="modelValue.regularDisplayLabel"
          :disabled="busy || !modelValue.regularsEnabled"
          @input="patch({ regularDisplayLabel: ($event.target as HTMLInputElement).value })"
        />
      </div>

      <div class="md:col-span-2">
        <label class="inline-flex items-center text-xs font-semibold mb-1" for="league-regular-percent">
          Threshold %
          <InfoTooltip text="Minimum attendance percentage over the recent match window (default 40%)." />
        </label>
        <input
          id="league-regular-percent"
          class="ms-input ms-input-sm"
          type="number"
          min="1"
          max="100"
          :value="modelValue.regularPercent"
          :disabled="busy || !modelValue.regularsEnabled"
          @input="patch({ regularPercent: Number(($event.target as HTMLInputElement).value) })"
        />
      </div>

      <div class="md:col-span-2">
        <label class="inline-flex items-center text-xs font-semibold mb-1" for="league-regular-window">
          Window Games
          <InfoTooltip text="Number of recent completed League matches evaluated (uses min(completed, window) so Match 1 qualifies at 100%)." />
        </label>
        <input
          id="league-regular-window"
          class="ms-input ms-input-sm"
          type="number"
          min="1"
          max="50"
          :value="modelValue.regularWindowSize"
          :disabled="busy || !modelValue.regularsEnabled"
          @input="patch({ regularWindowSize: Number(($event.target as HTMLInputElement).value) })"
        />
      </div>

      <div class="md:col-span-6">
        <label class="inline-flex items-center gap-2 text-xs cursor-pointer" for="league-regular-exhibition">
          <input
            id="league-regular-exhibition"
            class="ms-checkbox"
            type="checkbox"
            :checked="modelValue.regularCountExhibitionGames"
            :disabled="busy || !modelValue.regularsEnabled"
            @change="patch({ regularCountExhibitionGames: ($event.target as HTMLInputElement).checked })"
          />
          <span class="inline-flex items-center">
            Count Exhibition Games
            <InfoTooltip text="When on, matches marked CountsTowardStandings = false still count toward Regular attendance." />
          </span>
        </label>
      </div>

      <div class="md:col-span-6">
        <label class="inline-flex items-center gap-2 text-xs cursor-pointer" for="league-regular-stage">
          <input
            id="league-regular-stage"
            class="ms-checkbox"
            type="checkbox"
            :checked="modelValue.showRegularOnStage"
            :disabled="busy || !modelValue.regularsEnabled"
            @change="patch({ showRegularOnStage: ($event.target as HTMLInputElement).checked })"
          />
          <span class="inline-flex items-center">
            Show Badge on Stage
            <InfoTooltip text="Displays the Regular badge next to qualifying players on the public Stage display." />
          </span>
        </label>
      </div>
    </div>
  </form>
</template>
