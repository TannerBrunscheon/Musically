<script setup lang="ts">
import { CheckCircle2, Hash, Plus, Search, Ticket, Trash2, Trophy } from '@lucide/vue';
import { type Component, computed, ref } from 'vue';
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

function descriptorIcon(ruleKey: string): Component {
  switch (ruleKey) {
    case 'song_participation':
      return CheckCircle2;
    case 'song_winner':
      return Trophy;
    case 'song_score_suffix':
      return Hash;
    case 'song_score_contains':
      return Search;
    default:
      return Ticket;
  }
}

function descriptorIconClass(ruleKey: string): string {
  switch (ruleKey) {
    case 'song_participation':
      return 'text-success';
    case 'song_winner':
    case 'song_score_suffix':
      return 'text-accent';
    case 'song_score_contains':
      return 'text-info';
    default:
      return 'text-ink-muted';
  }
}
</script>

<template>
  <div class="ms-subcard p-3 flex flex-col gap-3" data-testid="host-raffle-rules-section">
    <div class="flex justify-between items-center gap-2 flex-wrap">
      <div>
        <div class="font-semibold inline-flex items-center gap-1.5">
          <Ticket :size="16" class="text-accent shrink-0" aria-hidden="true" />
          <span>Drink Raffles</span>
          <InfoTooltip
            label="Drink Raffles"
            text="Players earn numbered raffle tickets during songs. Draw winners between songs or rounds on the Stage Display."
          />
        </div>
        <div class="text-xs text-ink-muted">
          Locked once Round 1 starts. Disabled automatically on Hardcore Purist.
        </div>
      </div>
      <label class="inline-flex items-center gap-2 text-xs text-ink cursor-pointer" for="rafflesEnabledSwitch">
        <input
          id="rafflesEnabledSwitch"
          type="checkbox"
          class="ms-checkbox"
          :checked="current.enabled"
          :disabled="disabled"
          @change="toggleEnabled"
        />
        <span>{{ current.enabled ? 'Enabled' : 'Disabled' }}</span>
      </label>
    </div>

    <template v-if="current.enabled">
      <div class="flex flex-col divide-y divide-white/10">
        <div
          v-for="(rule, index) in rules"
          :key="`${rule.ruleKey}-${index}`"
          class="flex items-center justify-between flex-wrap gap-2 py-2"
        >
          <div class="flex items-center gap-2">
            <input
              type="checkbox"
              class="ms-checkbox"
              :checked="rule.enabled"
              :disabled="disabled"
              :aria-label="`Enable ${ruleTitle(rule)} rule`"
              @change="
                updateRule(index, { enabled: ($event.target as HTMLInputElement).checked })
              "
            />
            <span class="text-xs font-semibold">{{ ruleTitle(rule) }}</span>
            <InfoTooltip :label="ruleTitle(rule)" :text="ruleTooltip(rule)" />
          </div>

          <div class="flex items-center gap-2 flex-wrap">
            <template v-if="isPatternRule(rule)">
              <label class="text-xs text-ink-muted mb-0">Digits</label>
              <input
                type="text"
                class="ms-input ms-input-sm font-mono w-[4.5rem]"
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

            <label class="text-xs text-ink-muted mb-0">Tickets</label>
            <input
              type="number"
              min="1"
              max="50"
              class="ms-input ms-input-sm font-mono w-[4.5rem]"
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
              class="ms-btn ms-btn-sm ms-btn-ghost text-danger px-2"
              :disabled="disabled"
              aria-label="Remove score rule"
              @click="removeRule(index)"
            >
              <Trash2 :size="14" aria-hidden="true" />
            </button>
          </div>
        </div>
      </div>

      <div v-if="addableDescriptors.length > 0" class="relative">
        <button
          type="button"
          class="ms-btn ms-btn-sm ms-btn-ghost"
          :aria-expanded="addMenuOpen"
          :disabled="disabled"
          data-testid="add-raffle-rule-btn"
          @click="addMenuOpen = !addMenuOpen"
        >
          <Plus :size="14" aria-hidden="true" />
          <span>Add Rule</span>
        </button>
        <ul
          v-if="addMenuOpen"
          class="list-none m-0 p-1 absolute left-0 mt-1 min-w-[12rem] rounded-md bg-elevated border border-white/20 shadow-lg z-20"
          data-testid="add-raffle-rule-menu"
        >
          <li v-for="descriptor in addableDescriptors" :key="descriptor.ruleKey">
            <button
              type="button"
              class="w-full text-left px-2.5 py-1.5 rounded text-xs text-ink hover:bg-white/10 inline-flex items-center gap-2 cursor-pointer"
              :disabled="disabled"
              @click="
                addRule(descriptor);
                addMenuOpen = false;
              "
            >
              <component
                :is="descriptorIcon(descriptor.ruleKey)"
                :size="14"
                :class="descriptorIconClass(descriptor.ruleKey)"
                aria-hidden="true"
              />
              <span>{{ descriptor.label }}</span>
            </button>
          </li>
        </ul>
      </div>
    </template>
  </div>
</template>
