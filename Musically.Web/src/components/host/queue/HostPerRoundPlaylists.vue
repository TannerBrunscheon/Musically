<script setup lang="ts">
import type { MusicProviderType, PerRoundSourceConfig, SpotifyPlaylistSummary } from '@/types/game';
import { clampSongsPerRound, MAX_SONGS_PER_ROUND, MIN_SONGS_PER_ROUND } from '@/utils/maskUtils';
import {
  DEFAULT_SONG_DURATION_SECONDS,
  SONG_DURATION_PRESET_SECONDS,
} from '@/utils/gameRulePresets';

const props = defineProps<{
  providerType: MusicProviderType;
  totalRoundsCount: number;
  songsPerRoundCount: number;
  defaultSongDurationSeconds?: number;
  spotifyConfigured?: boolean | null;
  spotifyConnected: boolean | null;
  spotifyPlaylists: SpotifyPlaylistSummary[];
}>();

const perRoundOverrides = defineModel<Record<number, PerRoundSourceConfig>>('perRoundOverrides', {
  required: true,
});

function getPerRoundConfig(roundIdx: number): PerRoundSourceConfig {
  const existing = perRoundOverrides.value[roundIdx];
  return {
    providerType: props.providerType,
    externalPlaylistId:
      props.providerType === 'spotify' && existing?.providerType === 'spotify'
        ? existing.externalPlaylistId
        : '',
    songsPerRound: existing?.songsPerRound ?? props.songsPerRoundCount,
    songDurationSecondsOverride: existing?.songDurationSecondsOverride ?? null,
  };
}

function getSelectedPlaylistId(roundIdx: number): string {
  return getPerRoundConfig(roundIdx).externalPlaylistId;
}

function handlePlaylistChange(roundIdx: number, event: Event): void {
  const target = event.target;
  if (!(target instanceof HTMLSelectElement)) {
    return;
  }

  const existing = getPerRoundConfig(roundIdx);
  perRoundOverrides.value = {
    ...perRoundOverrides.value,
    [roundIdx]: {
      ...existing,
      providerType: 'spotify',
      externalPlaylistId: target.value,
    },
  };
}

function handleSongsChange(roundIdx: number, event: Event): void {
  const target = event.target;
  if (!(target instanceof HTMLInputElement)) {
    return;
  }

  const parsed = Number.parseInt(target.value, 10);
  if (Number.isNaN(parsed)) {
    return;
  }

  const existing = getPerRoundConfig(roundIdx);
  perRoundOverrides.value = {
    ...perRoundOverrides.value,
    [roundIdx]: {
      ...existing,
      providerType: props.providerType,
      songsPerRound: clampSongsPerRound(parsed),
    },
  };
}

function handleDurationChange(roundIdx: number, event: Event): void {
  const target = event.target;
  if (!(target instanceof HTMLSelectElement)) {
    return;
  }

  const existing = getPerRoundConfig(roundIdx);
  perRoundOverrides.value = {
    ...perRoundOverrides.value,
    [roundIdx]: {
      ...existing,
      providerType: props.providerType,
      songDurationSecondsOverride: target.value === '' ? null : Number(target.value),
    },
  };
}

function getPlaylistTrackCount(config: PerRoundSourceConfig): number | null {
  if (props.providerType !== 'spotify' || !config.externalPlaylistId) {
    return null;
  }
  return props.spotifyPlaylists.find((p) => p.id === config.externalPlaylistId)?.trackCount ?? null;
}

function getRoundSongsCount(roundIdx: number): number {
  return getPerRoundConfig(roundIdx).songsPerRound ?? props.songsPerRoundCount;
}
</script>

<template>
  <div class="ms-subcard p-3">
    <div class="font-semibold text-sm text-ink">
      {{ providerType === 'spotify' ? 'Round Playlists' : 'Round Settings' }}
    </div>
    <div class="text-xs text-ink-muted mt-1">
      <template v-if="providerType === 'spotify'">
        Choose a Spotify playlist, song count, and optional clip duration for each round.
      </template>
      <template v-else>
        Customize song count and optional clip duration for each round (Built-in Demo Pack).
      </template>
    </div>

    <div class="flex flex-col gap-2 mt-3">
      <div
        v-for="rIdx in totalRoundsCount"
        :key="rIdx"
        class="p-2 rounded border border-white/10 bg-canvas/60 flex flex-col gap-2"
      >
        <div class="flex items-center gap-2 flex-wrap">
          <span class="font-semibold text-xs text-ink min-w-[4.5rem]">
            Round {{ rIdx }}
          </span>

          <select
            v-if="providerType === 'spotify'"
            :aria-label="`Round ${rIdx} playlist`"
            :value="getSelectedPlaylistId(rIdx)"
            :disabled="!spotifyConnected || spotifyPlaylists.length === 0"
            class="ms-select ms-select-sm flex-1 min-w-[11rem]"
            @change="handlePlaylistChange(rIdx, $event)"
          >
            <option value="" disabled>Select a playlist...</option>
            <option v-for="pl in spotifyPlaylists" :key="pl.id" :value="pl.id">
              {{ pl.name }} ({{ pl.trackCount }} tracks)
            </option>
          </select>

          <div class="flex items-center gap-1" :class="{ 'ml-auto': providerType !== 'spotify' }">
            <label :for="`roundSongs-${rIdx}`" class="text-xs text-ink-muted mb-0">Songs</label>
            <input
              :id="`roundSongs-${rIdx}`"
              type="number"
              :min="MIN_SONGS_PER_ROUND"
              :max="MAX_SONGS_PER_ROUND"
              :value="getRoundSongsCount(rIdx)"
              class="ms-input ms-input-sm text-center font-mono w-[4.25rem]"
              @change="handleSongsChange(rIdx, $event)"
            />
          </div>

          <div class="flex items-center gap-1">
            <label :for="`roundDuration-${rIdx}`" class="text-xs text-ink-muted mb-0">Time</label>
            <select
              :id="`roundDuration-${rIdx}`"
              :aria-label="`Round ${rIdx} song duration`"
              :value="getPerRoundConfig(rIdx).songDurationSecondsOverride ?? ''"
              class="ms-select ms-select-sm font-mono w-[8.25rem]"
              @change="handleDurationChange(rIdx, $event)"
            >
              <option value="">
                Default ({{ defaultSongDurationSeconds ?? DEFAULT_SONG_DURATION_SECONDS }}s)
              </option>
              <option v-for="sec in SONG_DURATION_PRESET_SECONDS" :key="sec" :value="sec">
                {{ sec }}s
              </option>
              <option :value="90">90s</option>
            </select>
          </div>
        </div>

        <div
          v-if="
            getPlaylistTrackCount(getPerRoundConfig(rIdx)) !== null &&
            getPlaylistTrackCount(getPerRoundConfig(rIdx))! < getRoundSongsCount(rIdx)
          "
          class="text-xs text-accent"
        >
          Playlist has {{ getPlaylistTrackCount(getPerRoundConfig(rIdx)) }} songs; Round
          {{ rIdx }} will cap cleanly to {{ getPlaylistTrackCount(getPerRoundConfig(rIdx)) }}
          songs.
        </div>
      </div>
    </div>
  </div>
</template>
