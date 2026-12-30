<script setup lang="ts">
import { Lock, Users } from '@lucide/vue';
import InfoTooltip from '@/components/shared/InfoTooltip.vue';
import { CompetitionFormat, type MatchEventSettingsDto } from '@/types/game';

const model = defineModel<MatchEventSettingsDto>({ required: true });

withDefaults(
  defineProps<{
    locked?: boolean;
    disabled?: boolean;
    idPrefix?: string;
  }>(),
  {
    locked: false,
    disabled: false,
    idPrefix: 'matchSettings',
  },
);

const MIN_TEAM_SIZE = 2;
const MAX_TEAM_SIZE = 12;

function setFormat(format: CompetitionFormat): void {
  model.value = { ...model.value, competitionFormat: format };
}

function handleMaxTeamSizeInput(event: Event): void {
  const value = Number((event.target as HTMLInputElement).value);
  model.value = {
    ...model.value,
    maxTeamSize: Number.isFinite(value)
      ? Math.max(MIN_TEAM_SIZE, Math.min(MAX_TEAM_SIZE, Math.round(value)))
      : 6,
  };
}

function updateField<K extends keyof MatchEventSettingsDto>(
  key: K,
  value: MatchEventSettingsDto[K],
): void {
  model.value = { ...model.value, [key]: value };
}
</script>

<template>
  <section class="ms-subcard p-3" data-testid="match-event-settings-section">
    <div class="flex justify-between items-center flex-wrap gap-2 mb-2">
      <div class="font-semibold text-xs text-ink inline-flex items-center gap-1">
        <Users :size="14" class="text-accent shrink-0" aria-hidden="true" />
        <span>Match / Event Settings</span>
        <InfoTooltip
          label="Match / Event Settings"
          text="Single-game format options kept separate from Game Rules presets. Locked once Round 1 starts."
        />
      </div>
      <span
        v-if="locked"
        class="ms-badge ms-badge-muted"
        data-testid="match-settings-locked-badge"
      >
        <Lock :size="11" aria-hidden="true" />
        <span>Locked (Round 1 Started)</span>
      </span>
      <span v-else class="ms-badge bg-canvas border border-white/15 text-accent">
        {{ model.competitionFormat === CompetitionFormat.Teams ? 'Teams Mode' : 'Solo' }}
      </span>
    </div>

    <div class="grid grid-cols-1 md:grid-cols-2 gap-3">
      <!-- Competition Format -->
      <div>
        <div class="text-xs text-ink-muted mb-1 inline-flex items-center">
          <span>Competition Format</span>
          <InfoTooltip
            label="Competition Format"
            text="Play individually (Solo) or let tables group into Teams where each song uses the team's highest member score."
          />
        </div>
        <div class="grid grid-cols-2 gap-2">
          <button
            type="button"
            class="ms-choice-card text-left p-2"
            :class="{ 'ms-choice-card--active': model.competitionFormat === CompetitionFormat.Solo }"
            :aria-pressed="model.competitionFormat === CompetitionFormat.Solo"
            :disabled="locked || disabled"
            @click="setFormat(CompetitionFormat.Solo)"
          >
            <span class="font-semibold text-xs block">Solo</span>
            <span class="text-ink-muted block text-[0.72rem]">Every player ranks alone</span>
          </button>
          <button
            type="button"
            class="ms-choice-card text-left p-2"
            :class="{ 'ms-choice-card--active': model.competitionFormat === CompetitionFormat.Teams }"
            :aria-pressed="model.competitionFormat === CompetitionFormat.Teams"
            :disabled="locked || disabled"
            @click="setFormat(CompetitionFormat.Teams)"
          >
            <span class="font-semibold text-xs block">Teams</span>
            <span class="text-ink-muted block text-[0.72rem]">Best score per song counts</span>
          </button>
        </div>
      </div>

      <!-- Optional Event Title -->
      <div>
        <div class="inline-flex items-center mb-1">
          <label :for="`${idPrefix}EventTitle`" class="text-xs text-ink-muted">
            Event Title (optional)
          </label>
          <InfoTooltip
            label="Event Title"
            text="Shown in the Lobby and on the Stage Display for themed nights or venue events."
          />
        </div>
        <input
          :id="`${idPrefix}EventTitle`"
          type="text"
          maxlength="80"
          class="ms-input ms-input-sm"
          placeholder="e.g. Taproom Tuesday Trivia"
          :value="model.eventTitle ?? ''"
          :disabled="locked || disabled"
          @input="updateField('eventTitle', ($event.target as HTMLInputElement).value || null)"
        />
      </div>

      <!-- Team-specific settings -->
      <template v-if="model.competitionFormat === CompetitionFormat.Teams">
        <div>
          <div class="text-xs text-ink-muted flex justify-between items-center mb-1">
            <span class="inline-flex items-center">
              <label :for="`${idPrefix}MaxTeamSize`">Max Team Size</label>
              <InfoTooltip
                label="Max Team Size"
                text="Maximum number of players allowed on one team (2–12)."
              />
            </span>
            <span class="text-ink font-semibold font-mono">{{ model.maxTeamSize }}</span>
          </div>
          <input
            :id="`${idPrefix}MaxTeamSize`"
            type="range"
            :min="MIN_TEAM_SIZE"
            :max="MAX_TEAM_SIZE"
            step="1"
            class="w-full accent-accent"
            :value="model.maxTeamSize"
            :disabled="locked || disabled"
            @input="handleMaxTeamSizeInput"
          />
        </div>

        <div class="flex items-center gap-1">
          <label class="inline-flex items-center gap-2 text-xs text-ink cursor-pointer" :for="`${idPrefix}AllowCreate`">
            <input
              :id="`${idPrefix}AllowCreate`"
              type="checkbox"
              switch
              role="switch"
              class="ms-switch"
              :checked="model.allowTeamCreationInLobby"
              :disabled="locked || disabled"
              @change="
                updateField('allowTeamCreationInLobby', ($event.target as HTMLInputElement).checked)
              "
            />
            <span>Allow Team Creation in Lobby</span>
          </label>
          <InfoTooltip
            label="Allow Team Creation"
            text="Lets players create new teams and generate shareable 4-character codes while in the Lobby."
          />
        </div>

        <div class="md:col-span-2 inline-flex items-center gap-1">
          <label class="inline-flex items-center gap-2 text-xs text-ink cursor-pointer" :for="`${idPrefix}ShowMembersOnStage`">
            <input
              :id="`${idPrefix}ShowMembersOnStage`"
              type="checkbox"
              switch
              role="switch"
              class="ms-switch"
              :checked="model.showTeamMembersOnStage"
              :disabled="disabled"
              @change="
                updateField('showTeamMembersOnStage', ($event.target as HTMLInputElement).checked)
              "
            />
            <span>Show Team Members on Stage</span>
          </label>
          <InfoTooltip
            label="Show Team Members on Stage"
            text="Live toggle (can be changed anytime). When off, the Stage Display shows only team names and scores without listing individual teammates underneath."
          />
        </div>
      </template>

      <!-- Require Registered Account -->
      <div class="md:col-span-2 inline-flex items-center gap-1">
        <label class="inline-flex items-center gap-2 text-xs text-ink cursor-pointer" :for="`${idPrefix}RequireAccount`">
          <input
            :id="`${idPrefix}RequireAccount`"
            type="checkbox"
            switch
            role="switch"
            class="ms-switch"
            :checked="model.requireRegisteredAccount"
            :disabled="locked || disabled"
            @change="
              updateField('requireRegisteredAccount', ($event.target as HTMLInputElement).checked)
            "
          />
          <span>Require Registered Account</span>
        </label>
        <InfoTooltip
          label="Require Registered Account"
          text="Requires players to sign in before joining so scores and badges stay linked to your account."
        />
      </div>
    </div>
  </section>
</template>
