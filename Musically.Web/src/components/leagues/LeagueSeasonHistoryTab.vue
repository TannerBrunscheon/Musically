<script setup lang="ts">
import { Trophy } from '@lucide/vue';
import { computed, ref } from 'vue';
import { seasonsApi } from '@/services/seasonsApi';
import {
  type SeasonDetailDto,
  SeasonScoringMode,
  SeasonStatus,
  type SeasonSummaryDto,
} from '@/types/seasons';

const props = defineProps<{
  slug: string;
  seasons: SeasonSummaryDto[];
}>();

const archivedSeasons = computed(() =>
  props.seasons.filter((s) => s.status === SeasonStatus.Archived),
);

const expandedId = ref<string | null>(null);
const detailsById = ref<Record<string, SeasonDetailDto>>({});
const loadingId = ref<string | null>(null);
const error = ref('');

async function toggleExpand(seasonId: string) {
  if (expandedId.value === seasonId) {
    expandedId.value = null;
    return;
  }
  expandedId.value = seasonId;
  if (detailsById.value[seasonId]) {
    return;
  }
  loadingId.value = seasonId;
  error.value = '';
  try {
    detailsById.value[seasonId] = await seasonsApi.getSeasonDetail(props.slug, seasonId);
  } catch (err) {
    error.value = err instanceof Error ? err.message : 'Unable to load season archive.';
  } finally {
    loadingId.value = null;
  }
}

function scoringLabel(mode: SeasonScoringMode): string {
  return mode === SeasonScoringMode.NightlyPlacementPoints
    ? 'Nightly Placement Points'
    : 'Cumulative Points';
}
</script>

<template>
  <div class="flex flex-col gap-3">
    <div v-if="error" class="ms-alert ms-alert-danger py-2 text-xs mb-0">{{ error }}</div>

    <div v-if="archivedSeasons.length === 0" class="ms-card p-4 text-center text-ink-muted">
      No archived seasons yet. Completed seasons and champions will appear here.
    </div>

    <div v-for="season in archivedSeasons" :key="season.seasonId" class="ms-card p-3.5 md:p-4 text-ink">
      <div class="flex flex-wrap justify-between items-center gap-2">
        <div>
          <h3 class="text-lg font-bold mb-1">
            Season {{ season.seasonNumber }} — {{ season.name }}
          </h3>
          <div class="text-xs text-ink-muted flex flex-wrap gap-2">
            <span>{{ scoringLabel(season.rules.scoringMode) }}</span>
            <span v-if="season.rules.dropLowestWeeks > 0">· Drop lowest {{ season.rules.dropLowestWeeks }}</span>
            <span>· {{ season.countedMatches }} counted match{{ season.countedMatches === 1 ? '' : 'es' }}</span>
          </div>
          <div v-if="season.champions.length > 0" class="mt-2 flex flex-wrap gap-2 items-center">
            <span class="ms-badge ms-badge-accent">
              <Trophy :size="12" aria-hidden="true" />
              <span>Season Champion{{ season.champions.length > 1 ? 's' : '' }}</span>
            </span>
            <span v-for="champ in season.champions" :key="champ.entityId" class="font-semibold text-accent text-sm">
              {{ champ.entityName }} ({{ champ.finalPoints.toLocaleString() }} pts)
            </span>
          </div>
          <div v-else class="text-xs text-ink-muted mt-1">No matches played</div>
        </div>
        <button
          type="button"
          class="ms-btn ms-btn-sm ms-btn-ghost"
          @click="toggleExpand(season.seasonId)"
        >
          {{ expandedId === season.seasonId ? 'Hide Archive' : 'View Standings & Matches' }}
        </button>
      </div>

      <div v-if="expandedId === season.seasonId" class="mt-3 pt-3 border-t border-white/10">
        <div v-if="loadingId === season.seasonId" class="text-xs text-ink-muted">Loading archive…</div>
        <template v-else-if="detailsById[season.seasonId]">
          <h4 class="text-sm font-bold text-accent mb-2">Final Frozen Standings</h4>
          <div v-if="detailsById[season.seasonId]!.standings.entries.length === 0" class="text-xs text-ink-muted mb-3">
            No counted matches recorded.
          </div>
          <div v-else class="overflow-x-auto mb-3">
            <table class="ms-table">
              <thead>
                <tr>
                  <th class="text-left w-12">#</th>
                  <th class="text-left">Entry</th>
                  <th class="text-right">Games</th>
                  <th class="text-right">Wins</th>
                  <th class="text-right">Season Pts</th>
                </tr>
              </thead>
              <tbody>
                <tr v-for="entry in detailsById[season.seasonId]!.standings.entries" :key="entry.entityId">
                  <td class="font-bold text-accent tabular-nums">{{ entry.rank }}</td>
                  <td>
                    <div class="font-semibold">{{ entry.entityName }}</div>
                    <div v-if="entry.activeMembers.length > 0" class="text-xs text-ink-muted">
                      {{ entry.activeMembers.map((m) => m.displayName).join(', ') }}
                    </div>
                  </td>
                  <td class="text-right tabular-nums">{{ entry.gamesPlayed }}</td>
                  <td class="text-right tabular-nums">{{ entry.wins }}</td>
                  <td class="text-right font-semibold text-accent tabular-nums">{{ entry.seasonPoints.toLocaleString() }}</td>
                </tr>
              </tbody>
            </table>
          </div>

          <h4 class="text-sm font-bold text-accent mb-2">Matches</h4>
          <div v-if="detailsById[season.seasonId]!.matches.length === 0" class="text-xs text-ink-muted">
            No matches attached to this season.
          </div>
          <div v-else class="overflow-x-auto">
            <table class="ms-table">
              <thead>
                <tr>
                  <th class="text-left">Room</th>
                  <th class="text-left">Winner</th>
                  <th class="text-right">Points</th>
                  <th class="text-left">Status</th>
                </tr>
              </thead>
              <tbody>
                <tr v-for="match in detailsById[season.seasonId]!.matches" :key="match.roomCode">
                  <td>
                    <RouterLink :to="`/replay/${match.roomCode}`" class="text-accent no-underline font-semibold hover:underline">
                      {{ match.roomCode }}
                    </RouterLink>
                  </td>
                  <td>{{ match.winnerName || '—' }}</td>
                  <td class="text-right tabular-nums">{{ match.winnerPoints.toLocaleString() }}</td>
                  <td>
                    <span v-if="match.isVoided" class="ms-badge ms-badge-danger">
                      Voided{{ match.voidReason ? `: ${match.voidReason}` : '' }}
                    </span>
                    <span v-else class="ms-badge" :class="match.countsTowardStandings ? 'ms-badge-success' : 'ms-badge-muted'">
                      {{ match.countsTowardStandings ? 'Standings' : 'Exhibition' }}
                    </span>
                  </td>
                </tr>
              </tbody>
            </table>
          </div>
        </template>
      </div>
    </div>
  </div>
</template>
