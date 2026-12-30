<script setup lang="ts">
import type { MusicProviderType, PerRoundSourceConfig, SpotifyPlaylistSummary } from '@/types/game';
import { clampSongsPerRound, MAX_SONGS_PER_ROUND, MIN_SONGS_PER_ROUND } from '@/utils/maskUtils';
import {
  DEFAULT_SONG_DURATION_SECONDS,
  SONG_DURATION_PRESET_SECONDS,
} from '@/utils/gameRulePresets';

const LOCAL_SOURCE_VALUE = 'local:';

const props = defineProps<{
  totalRoundsCount: number;
  songsPerRoundCount: number;
  defaultProvider: MusicProviderType;
  defaultPlaylistId: string;
  defaultSongDurationSeconds?: number;
  spotifyConfigured?: boolean | null;
  spotifyConnected: boolean | null;
  spotifyPlaylists: SpotifyPlaylistSummary[];
}>();

const customizePerRound = defineModel<boolean>('customizePerRound', { required: true });
const perRoundOverrides = defineModel<Record<number, PerRoundSourceConfig>>('perRoundOverrides', {
  required: true,
});

function getPerRoundConfig(roundIdx: number): PerRoundSourceConfig {
  return (
    perRoundOverrides.value[roundIdx] ?? {
      providerType: props.defaultProvider,
      externalPlaylistId: props.defaultPlaylistId,
      songsPerRound: props.songsPerRoundCount,
    }
  );
}

function getSourceSelectValue(roundIdx: number): string {
  const cfg = getPerRoundConfig(roundIdx);
  if (cfg.providerType === 'spotify' && cfg.externalPlaylistId) {
    return `spotify:${cfg.externalPlaylistId}`;
  }
  return LOCAL_SOURCE_VALUE;
}

function handleSourceChange(roundIdx: number, event: Event): void {
  const target = event.target;
  if (!(target instanceof HTMLSelectElement)) {
    return;
  }

  const existing = getPerRoundConfig(roundIdx);
  const raw = target.value;
  if (raw.startsWith('spotify:')) {
    perRoundOverrides.value = {
      ...perRoundOverrides.value,
      [roundIdx]: {
        providerType: 'spotify',
        externalPlaylistId: raw.slice('spotify:'.length),
        songsPerRound: existing.songsPerRound,
      },
    };
    return;
  }

  perRoundOverrides.value = {
    ...perRoundOverrides.value,
    [roundIdx]: {
      providerType: 'local',
      externalPlaylistId: '',
      songsPerRound: existing.songsPerRound,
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
      songDurationSecondsOverride: target.value === '' ? null : Number(target.value),
    },
  };
}

function getPlaylistTrackCount(config: PerRoundSourceConfig): number | null {
  if (config.providerType !== 'spotify' || !config.externalPlaylistId) {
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
    <div class="form-check form-switch">
      <input
        id="setupCustomizePerRound"
        v-model="customizePerRound"
        class="form-check-input"
        type="checkbox"
        role="switch"
      />
      <label class="form-check-label fw-semibold" for="setupCustomizePerRound">
        Customize per Round
      </label>
    </div>
    <div class="small text-secondary mt-1">
      Override song counts and playlists individually for each round.
    </div>

    <div v-if="customizePerRound" class="d-flex flex-column gap-2 mt-3">
      <div v-if="!spotifyConnected" class="small text-secondary">
        <template v-if="spotifyConfigured === false">
          Only Built-in Demo Pack is available on this server. You can still customize songs per
          round below.
        </template>
        <template v-else>
          Connect Spotify Premium above to assign different Spotify playlists per round. You can
          still customize songs per round below.
        </template>
      </div>

      <div
        v-for="rIdx in totalRoundsCount"
        :key="rIdx"
        class="p-2 rounded border border-secondary-subtle bg-dark bg-opacity-50 d-flex flex-column gap-2"
      >
        <div class="d-flex align-items-center gap-2 flex-wrap">
          <span class="fw-semibold small text-light" style="min-width: 4.5rem">
            Round {{ rIdx }}
          </span>

          <select
            :aria-label="`Round ${rIdx} playlist`"
            :value="getSourceSelectValue(rIdx)"
            :disabled="!spotifyConnected || spotifyPlaylists.length === 0"
            class="form-select form-select-sm bg-dark text-light border-secondary flex-grow-1"
            style="min-width: 11rem"
            @change="handleSourceChange(rIdx, $event)"
          >
            <option :value="LOCAL_SOURCE_VALUE">Built-in Demo Pack</option>
            <optgroup
              v-if="spotifyConnected && spotifyPlaylists.length > 0"
              label="Spotify Playlists"
            >
              <option v-for="pl in spotifyPlaylists" :key="pl.id" :value="`spotify:${pl.id}`">
                {{ pl.name }} ({{ pl.trackCount }} tracks)
              </option>
            </optgroup>
          </select>

          <div class="d-flex align-items-center gap-1">
            <label :for="`roundSongs-${rIdx}`" class="small text-secondary mb-0">Songs</label>
            <input
              :id="`roundSongs-${rIdx}`"
              type="number"
              :min="MIN_SONGS_PER_ROUND"
              :max="MAX_SONGS_PER_ROUND"
              :value="getRoundSongsCount(rIdx)"
              class="form-control form-control-sm bg-dark text-light border-secondary text-center font-monospace"
              style="width: 4.25rem"
              @change="handleSongsChange(rIdx, $event)"
            />
          </div>

          <div class="d-flex align-items-center gap-1">
            <label :for="`roundDuration-${rIdx}`" class="small text-secondary mb-0">Time</label>
            <select
              :id="`roundDuration-${rIdx}`"
              :aria-label="`Round ${rIdx} song duration`"
              :value="getPerRoundConfig(rIdx).songDurationSecondsOverride ?? ''"
              class="form-select form-select-sm bg-dark text-light border-secondary font-monospace"
              style="width: 8.25rem"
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
          class="small text-warning"
        >
          Playlist has {{ getPlaylistTrackCount(getPerRoundConfig(rIdx)) }} songs; Round
          {{ rIdx }} will cap cleanly to {{ getPlaylistTrackCount(getPerRoundConfig(rIdx)) }}
          songs.
        </div>
      </div>
    </div>
  </div>
</template>
