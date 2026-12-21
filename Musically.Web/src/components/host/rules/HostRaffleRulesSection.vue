<script setup lang="ts">
import { computed, ref } from 'vue';
import InfoTooltip from '@/components/shared/InfoTooltip.vue';
import type { RaffleOptionsDto, RaffleRuleConfigDto } from '@/types/game';
import {
  createDefaultRaffleOptions,
  getRaffleRuleDescriptor,
  RAFFLE_RULE_DESCRIPTORS,
  type RaffleRuleDescriptor,
} from '@/utils/gameRulePresets';

const { modelValue, disabled = false } = defineProps<{
  modelValue?: RaffleOptionsDto | null;
  disabled?: boolean;
}>();

const emit = defineEmits<{
  'update:modelValue': [value: RaffleOptionsDto];
}>();

const current = computed<RaffleOptionsDto>(() => modelValue ?? createDefaultRaffleOptions(true));
const rules = computed<readonly RaffleRuleConfigDto[]>(() => current.value.rules ?? []);

const addMenuOpen = ref(false);

const addableDescriptors = computed<readonly RaffleRuleDescriptor[]>(() =>
  RAFFLE_RULE_DESCRIPTORS.filter(
    (d) => d.allowMultiple || !rules.value.some((r) => r.ruleKey === d.ruleKey),
  ),
);

function update(next: RaffleOptionsDto): void {
  emit('update:modelValue', next);
}

function toggleEnabled(event: Event): void {
  const checked = (event.target as HTMLInputElement).checked;
  update({
    enabled: checked,
    rules:
      rules.value.length > 0
        ? rules.value.map((r) => ({ ...r }))
        : createDefaultRaffleOptions(checked).rules,
  });
}

function updateRule(index: number, patch: Partial<RaffleRuleConfigDto>): void {
  const nextRules = rules.value.map((r, i) => (i === index ? { ...r, ...patch } : { ...r }));
  update({ ...current.value, rules: nextRules });
}

function addRule(descriptor: RaffleRuleDescriptor): void {
  const nextRules = [
    ...rules.value.map((r) => ({ ...r })),
    {
      ruleKey: descriptor.ruleKey,
      enabled: true,
      ticketsAwarded: descriptor.defaultTicketsAwarded,
      suffix: descriptor.defaultPattern,
      priority: 50 + rules.value.length * 10,
    },
  ];
  update({ ...current.value, rules: nextRules });
}

function isPatternRule(rule: RaffleRuleConfigDto): boolean {
  return Boolean(getRaffleRuleDescriptor(rule.ruleKey)?.hasDigitPattern);
}

function isRemovableRule(rule: RaffleRuleConfigDto): boolean {
  return Boolean(getRaffleRuleDescriptor(rule.ruleKey)?.allowMultiple);
}

function removeRule(index: number): void {
  update({
    ...current.value,
    rules: rules.value.filter((_, i) => i !== index).map((r) => ({ ...r })),
  });
}

function ruleTitle(rule: RaffleRuleConfigDto): string {
  return getRaffleRuleDescriptor(rule.ruleKey)?.label ?? rule.ruleKey;
}

function ruleTooltip(rule: RaffleRuleConfigDto): string {
  return getRaffleRuleDescriptor(rule.ruleKey)?.tooltip ?? 'Custom raffle ticket trigger rule.';
}
</script>

<template>
  <div class="ms-subcard p-3 d-flex flex-column gap-3" data-testid="host-raffle-rules-section">
    <div class="d-flex justify-content-between align-items-center gap-2 flex-wrap">
      <div>
        <div class="fw-semibold">
          <i class="bi bi-ticket-perforated text-warning me-2"></i>Drink Raffles
          <InfoTooltip
            label="Drink Raffles"
            text="Players earn numbered raffle tickets during songs. Draw winners between songs or rounds on the Stage Display."
          />
        </div>
        <div class="small text-secondary">
          Locked once Round 1 starts. Disabled automatically on Hardcore Purist.
        </div>
      </div>
      <div class="form-check form-switch m-0">
        <input
          id="rafflesEnabledSwitch"
          type="checkbox"
          class="form-check-input"
          :checked="current.enabled"
          :disabled="disabled"
          @change="toggleEnabled"
        />
        <label class="form-check-label small" for="rafflesEnabledSwitch">
          {{ current.enabled ? 'Enabled' : 'Disabled' }}
        </label>
      </div>
    </div>

    <template v-if="current.enabled">
      <div class="d-flex flex-column gap-2">
        <div
          v-for="(rule, index) in rules"
          :key="`${rule.ruleKey}-${index}`"
          class="d-flex align-items-center justify-content-between flex-wrap gap-2 py-2 border-top border-secondary-subtle"
        >
          <div class="d-flex align-items-center gap-2">
            <input
              type="checkbox"
              class="form-check-input m-0"
              :checked="rule.enabled"
              :disabled="disabled"
              :aria-label="`Enable ${ruleTitle(rule)} rule`"
              @change="
                updateRule(index, { enabled: ($event.target as HTMLInputElement).checked })
              "
            />
            <span class="small fw-semibold">{{ ruleTitle(rule) }}</span>
            <InfoTooltip :label="ruleTitle(rule)" :text="ruleTooltip(rule)" />
          </div>

          <div class="d-flex align-items-center gap-2 flex-wrap">
            <template v-if="isPatternRule(rule)">
              <label class="small text-secondary mb-0">Digits</label>
              <input
                type="text"
                class="form-control form-control-sm bg-dark text-light border-secondary font-monospace"
                style="width: 4.5rem"
                :value="rule.suffix ?? ''"
                :disabled="disabled"
                placeholder="11"
                maxlength="6"
                @input="
                  updateRule(index, {
                    suffix: ($event.target as HTMLInputElement).value.replace(/\D/g, ''),
                  })
                "
              />
            </template>

            <label class="small text-secondary mb-0">Tickets</label>
            <input
              type="number"
              min="1"
              max="50"
              class="form-control form-control-sm bg-dark text-light border-secondary font-monospace"
              style="width: 4.5rem"
              :value="rule.ticketsAwarded"
              :disabled="disabled"
              @input="
                updateRule(index, {
                  ticketsAwarded: Math.max(
                    1,
                    Math.min(50, Number(($event.target as HTMLInputElement).value) || 1),
                  ),
                })
              "
            />

            <button
              v-if="isRemovableRule(rule)"
              type="button"
              class="btn btn-sm ms-btn-ghost text-danger px-2"
              :disabled="disabled"
              aria-label="Remove score rule"
              @click="removeRule(index)"
            >
              <i class="bi bi-trash"></i>
            </button>
          </div>
        </div>
      </div>

      <div v-if="addableDescriptors.length > 0" class="dropdown position-relative">
        <button
          type="button"
          class="btn btn-sm ms-btn-ghost dropdown-toggle"
          :aria-expanded="addMenuOpen"
          :disabled="disabled"
          data-testid="add-raffle-rule-btn"
          @click="addMenuOpen = !addMenuOpen"
        >
          <i class="bi bi-plus-lg me-1"></i>Add Rule
        </button>
        <ul
          v-if="addMenuOpen"
          class="dropdown-menu dropdown-menu-dark show position-absolute start-0 mt-1"
          data-testid="add-raffle-rule-menu"
        >
          <li v-for="descriptor in addableDescriptors" :key="descriptor.ruleKey">
            <button
              type="button"
              class="dropdown-item small"
              :disabled="disabled"
              @click="
                addRule(descriptor);
                addMenuOpen = false;
              "
            >
              <i class="bi me-2" :class="[descriptor.icon, descriptor.iconClass]"></i>
              {{ descriptor.label }}
            </button>
          </li>
        </ul>
      </div>
    </template>
  </div>
</template>
