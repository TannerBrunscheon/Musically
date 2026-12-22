<script setup lang="ts">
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
    <div class="d-flex justify-content-between align-items-center flex-wrap gap-2 mb-2">
      <div class="fw-semibold small text-light">
        <i class="bi bi-people-fill me-1 text-warning"></i>Match / Event Settings
        <InfoTooltip
          label="Match / Event Settings"
          text="Single-game format options kept separate from Game Rules presets. Locked once Round 1 starts."
        />
      </div>
      <span
        v-if="locked"
        class="badge bg-dark border border-secondary text-secondary"
        data-testid="match-settings-locked-badge"
      >
        <i class="bi bi-lock-fill me-1"></i>Locked (Round 1 Started)
      </span>
      <span v-else class="badge bg-dark border border-secondary text-warning">
        {{ model.competitionFormat === CompetitionFormat.Teams ? 'Teams Mode' : 'Solo' }}
      </span>
    </div>

    <div class="row g-3">
      <!-- Competition Format -->
      <div class="col-12 col-md-6">
        <div class="small text-secondary mb-1">
          Competition Format
          <InfoTooltip
            label="Competition Format"
            text="Play individually (Solo) or let tables group into Teams where each song uses the team's highest member score."
          />
        </div>
        <div class="d-grid gap-2" style="grid-template-columns: repeat(2, minmax(0, 1fr))">
          <button
            type="button"
            class="ms-choice-card text-start p-2"
            :class="{ 'ms-choice-card--active': model.competitionFormat === CompetitionFormat.Solo }"
            :aria-pressed="model.competitionFormat === CompetitionFormat.Solo"
            :disabled="locked || disabled"
            @click="setFormat(CompetitionFormat.Solo)"
          >
            <span class="fw-semibold small d-block">Solo</span>
            <span class="text-secondary d-block" style="font-size: 0.72rem">Every player ranks alone</span>
          </button>
          <button
            type="button"
            class="ms-choice-card text-start p-2"
            :class="{ 'ms-choice-card--active': model.competitionFormat === CompetitionFormat.Teams }"
            :aria-pressed="model.competitionFormat === CompetitionFormat.Teams"
            :disabled="locked || disabled"
            @click="setFormat(CompetitionFormat.Teams)"
          >
            <span class="fw-semibold small d-block">Teams</span>
            <span class="text-secondary d-block" style="font-size: 0.72rem">Best score per song counts</span>
          </button>
        </div>
      </div>

      <!-- Optional Event Title -->
      <div class="col-12 col-md-6">
        <label :for="`${idPrefix}EventTitle`" class="small text-secondary d-block mb-1">
          Event Title (optional)
          <InfoTooltip
            label="Event Title"
            text="Shown in the Lobby and on the Stage Display for themed nights or venue events."
          />
        </label>
        <input
          :id="`${idPrefix}EventTitle`"
          type="text"
          maxlength="80"
          class="form-control form-control-sm bg-dark text-light border-secondary"
          placeholder="e.g. Taproom Tuesday Trivia"
          :value="model.eventTitle ?? ''"
          :disabled="locked || disabled"
          @input="updateField('eventTitle', ($event.target as HTMLInputElement).value || null)"
        />
      </div>

      <!-- Team-specific settings -->
      <template v-if="model.competitionFormat === CompetitionFormat.Teams">
        <div class="col-12 col-md-6">
          <label
            :for="`${idPrefix}MaxTeamSize`"
            class="small text-secondary d-flex justify-content-between mb-1"
          >
            <span>
              Max Team Size
              <InfoTooltip
                label="Max Team Size"
                text="Maximum number of players allowed on one team (2–12)."
              />
            </span>
            <span class="text-light fw-semibold font-monospace">{{ model.maxTeamSize }}</span>
          </label>
          <input
            :id="`${idPrefix}MaxTeamSize`"
            type="range"
            :min="MIN_TEAM_SIZE"
            :max="MAX_TEAM_SIZE"
            step="1"
            class="form-range"
            :value="model.maxTeamSize"
            :disabled="locked || disabled"
            @input="handleMaxTeamSizeInput"
          />
        </div>

        <div class="col-12 col-md-6">
          <div class="form-check form-switch mt-md-3">
            <input
              :id="`${idPrefix}AllowCreate`"
              type="checkbox"
              role="switch"
              class="form-check-input"
              :checked="model.allowTeamCreationInLobby"
              :disabled="locked || disabled"
              @change="
                updateField('allowTeamCreationInLobby', ($event.target as HTMLInputElement).checked)
              "
            />
            <label class="form-check-label small text-light" :for="`${idPrefix}AllowCreate`">
              Allow Team Creation in Lobby
              <InfoTooltip
                label="Allow Team Creation"
                text="Lets players create new teams and generate shareable 4-character codes while in the Lobby."
              />
            </label>
          </div>
        </div>

        <div class="col-12">
          <div class="form-check form-switch mb-0">
            <input
              :id="`${idPrefix}ShowMembersOnStage`"
              type="checkbox"
              role="switch"
              class="form-check-input"
              :checked="model.showTeamMembersOnStage"
              :disabled="disabled"
              @change="
                updateField('showTeamMembersOnStage', ($event.target as HTMLInputElement).checked)
              "
            />
            <label class="form-check-label small text-light" :for="`${idPrefix}ShowMembersOnStage`">
              Show Team Members on Stage
              <InfoTooltip
                label="Show Team Members on Stage"
                text="Live toggle (can be changed anytime). When off, the Stage Display shows only team names and scores without listing individual teammates underneath."
              />
            </label>
          </div>
        </div>
      </template>

      <!-- Require Registered Account -->
      <div class="col-12">
        <div class="form-check form-switch mb-0">
          <input
            :id="`${idPrefix}RequireAccount`"
            type="checkbox"
            role="switch"
            class="form-check-input"
            :checked="model.requireRegisteredAccount"
            :disabled="locked || disabled"
            @change="
              updateField('requireRegisteredAccount', ($event.target as HTMLInputElement).checked)
            "
          />
          <label class="form-check-label small text-light" :for="`${idPrefix}RequireAccount`">
            Require Registered Account
            <InfoTooltip
              label="Require Registered Account"
              text="Requires players to sign in before joining so stats and league attribution are never lost."
            />
          </label>
        </div>
      </div>
    </div>
  </section>
</template>
