<script setup lang="ts">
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
  <div class="d-flex flex-column gap-3">
    <div v-if="error" class="alert alert-danger py-2 small mb-0">{{ error }}</div>

    <div v-if="archivedSeasons.length === 0" class="ms-card p-4 text-center text-light opacity-75">
      No archived seasons yet. Completed seasons and champions will appear here.
    </div>

    <div v-for="season in archivedSeasons" :key="season.seasonId" class="ms-card p-3 p-md-4 text-light">
      <div class="d-flex flex-wrap justify-content-between align-items-center gap-2">
        <div>
          <h3 class="h5 mb-1">
            Season {{ season.seasonNumber }} — {{ season.name }}
          </h3>
          <div class="small text-light opacity-75 d-flex flex-wrap gap-2">
            <span>{{ scoringLabel(season.rules.scoringMode) }}</span>
            <span v-if="season.rules.dropLowestWeeks > 0">· Drop lowest {{ season.rules.dropLowestWeeks }}</span>
            <span>· {{ season.countedMatches }} counted match{{ season.countedMatches === 1 ? '' : 'es' }}</span>
          </div>
          <div v-if="season.champions.length > 0" class="mt-2 d-flex flex-wrap gap-2 align-items-center">
            <span class="badge bg-warning text-dark">
              <i class="bi bi-trophy-fill me-1"></i>Season Champion{{ season.champions.length > 1 ? 's' : '' }}
            </span>
            <span v-for="champ in season.champions" :key="champ.entityId" class="fw-semibold text-warning">
              {{ champ.entityName }} ({{ champ.finalPoints.toLocaleString() }} pts)
            </span>
          </div>
          <div v-else class="small text-light opacity-75 mt-1">No matches played</div>
        </div>
        <button
          type="button"
          class="btn btn-sm ms-btn-ghost"
          @click="toggleExpand(season.seasonId)"
        >
          {{ expandedId === season.seasonId ? 'Hide Archive' : 'View Standings & Matches' }}
        </button>
      </div>

      <div v-if="expandedId === season.seasonId" class="mt-3 pt-3 border-top border-secondary">
        <div v-if="loadingId === season.seasonId" class="small text-light opacity-75">Loading archive…</div>
        <template v-else-if="detailsById[season.seasonId]">
          <h4 class="h6 text-warning mb-2">Final Frozen Standings</h4>
          <div v-if="detailsById[season.seasonId]!.standings.entries.length === 0" class="small text-light opacity-75 mb-3">
            No counted matches recorded.
          </div>
          <div v-else class="table-responsive mb-3">
            <table class="table table-dark table-sm align-middle mb-0">
              <thead>
                <tr>
                  <th style="width: 3rem">#</th>
                  <th>Entry</th>
                  <th class="text-end">Games</th>
                  <th class="text-end">Wins</th>
                  <th class="text-end">Season Pts</th>
                </tr>
              </thead>
              <tbody>
                <tr v-for="entry in detailsById[season.seasonId]!.standings.entries" :key="entry.entityId">
                  <td class="fw-bold text-warning">{{ entry.rank }}</td>
                  <td>
                    <div class="fw-semibold">{{ entry.entityName }}</div>
                    <div v-if="entry.activeMembers.length > 0" class="small text-light opacity-75">
                      {{ entry.activeMembers.map((m) => m.displayName).join(', ') }}
                    </div>
                  </td>
                  <td class="text-end">{{ entry.gamesPlayed }}</td>
                  <td class="text-end">{{ entry.wins }}</td>
                  <td class="text-end fw-semibold text-warning">{{ entry.seasonPoints.toLocaleString() }}</td>
                </tr>
              </tbody>
            </table>
          </div>

          <h4 class="h6 text-warning mb-2">Matches</h4>
          <div v-if="detailsById[season.seasonId]!.matches.length === 0" class="small text-light opacity-75">
            No matches attached to this season.
          </div>
          <div v-else class="table-responsive">
            <table class="table table-dark table-sm align-middle mb-0">
              <thead>
                <tr>
                  <th>Room</th>
                  <th>Winner</th>
                  <th class="text-end">Points</th>
                  <th>Status</th>
                </tr>
              </thead>
              <tbody>
                <tr v-for="match in detailsById[season.seasonId]!.matches" :key="match.roomCode">
                  <td>
                    <RouterLink :to="`/replay/${match.roomCode}`" class="text-warning text-decoration-none fw-semibold">
                      {{ match.roomCode }}
                    </RouterLink>
                  </td>
                  <td>{{ match.winnerName || '—' }}</td>
                  <td class="text-end">{{ match.winnerPoints.toLocaleString() }}</td>
                  <td>
                    <span v-if="match.isVoided" class="badge bg-danger">
                      Voided{{ match.voidReason ? `: ${match.voidReason}` : '' }}
                    </span>
                    <span v-else class="badge" :class="match.countsTowardStandings ? 'bg-success' : 'bg-secondary'">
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
