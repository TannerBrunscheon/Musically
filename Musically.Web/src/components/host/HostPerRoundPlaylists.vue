<script setup lang="ts">
import type { PerRoundSourceConfig } from '@/composables/useHostRoom';
import type { MusicProviderType, SpotifyPlaylistSummary } from '@/types/game';

const props = defineProps<{
  totalRoundsCount: number;
  songsPerRoundCount: number;
  defaultProvider: MusicProviderType;
  defaultPlaylistId: string;
  spotifyConnected: boolean | null;
  spotifyPlaylists: SpotifyPlaylistSummary[];
}>();

const customizePerRound = defineModel<boolean>('customizePerRound', { required: true });
const perRoundOverrides = defineModel<Record<number, PerRoundSourceConfig>>('perRoundOverrides', {
  required: true,
});

function setPerRoundProvider(roundIdx: number, provider: MusicProviderType): void {
  const existing = perRoundOverrides.value[roundIdx];
  perRoundOverrides.value = {
    ...perRoundOverrides.value,
    [roundIdx]: {
      providerType: provider,
      externalPlaylistId:
        provider === 'spotify'
          ? existing?.externalPlaylistId ||
            props.defaultPlaylistId ||
            props.spotifyPlaylists[0]?.id ||
            ''
          : '',
    },
  };
}

function handlePlaylistSelectChange(roundIdx: number, event: Event): void {
  const target = event.target;
  if (!(target instanceof HTMLSelectElement)) {
    return;
  }
  const existing = perRoundOverrides.value[roundIdx];
  perRoundOverrides.value = {
    ...perRoundOverrides.value,
    [roundIdx]: {
      providerType: existing?.providerType ?? 'spotify',
      externalPlaylistId: target.value,
    },
  };
}

function getPerRoundConfig(roundIdx: number): PerRoundSourceConfig {
  return (
    perRoundOverrides.value[roundIdx] ?? {
      providerType: props.defaultProvider,
      externalPlaylistId: props.defaultPlaylistId,
    }
  );
}

function getPlaylistTrackCount(config: PerRoundSourceConfig): number | null {
  if (config.providerType !== 'spotify' || !config.externalPlaylistId) {
    return null;
  }
  return props.spotifyPlaylists.find((p) => p.id === config.externalPlaylistId)?.trackCount ?? null;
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
        Customize Playlist per Round
      </label>
    </div>
    <div class="small text-secondary mt-1">
      Assign different providers or Spotify playlists to each Game Round.
    </div>

    <div v-if="customizePerRound" class="d-flex flex-column gap-2 mt-3">
      <div
        v-for="rIdx in totalRoundsCount"
        :key="rIdx"
        class="p-2 rounded border border-secondary-subtle bg-dark bg-opacity-50 d-flex flex-column gap-2"
      >
        <div class="d-flex justify-content-between align-items-center flex-wrap gap-2">
          <span class="fw-semibold small text-warning">Round {{ rIdx }}</span>
          <div class="btn-group btn-group-sm">
            <button
              type="button"
              class="btn"
              :class="
                getPerRoundConfig(rIdx).providerType === 'local'
                  ? 'btn-warning text-dark fw-semibold'
                  : 'btn-outline-secondary'
              "
              @click="setPerRoundProvider(rIdx, 'local')"
            >
              Demo Pack
            </button>
            <button
              v-if="spotifyConnected"
              type="button"
              class="btn"
              :class="
                getPerRoundConfig(rIdx).providerType === 'spotify'
                  ? 'btn-success fw-semibold'
                  : 'btn-outline-secondary'
              "
              @click="setPerRoundProvider(rIdx, 'spotify')"
            >
              Spotify
            </button>
          </div>
        </div>

        <div
          v-if="
            getPerRoundConfig(rIdx).providerType === 'spotify' && spotifyPlaylists.length > 0
          "
        >
          <select
            :value="getPerRoundConfig(rIdx).externalPlaylistId"
            class="form-select form-select-sm bg-dark text-light border-secondary"
            @change="handlePlaylistSelectChange(rIdx, $event)"
          >
            <option v-for="pl in spotifyPlaylists" :key="pl.id" :value="pl.id">
              {{ pl.name }} ({{ pl.trackCount }} tracks)
            </option>
          </select>
        </div>

        <div
          v-if="
            getPlaylistTrackCount(getPerRoundConfig(rIdx)) !== null &&
            getPlaylistTrackCount(getPerRoundConfig(rIdx))! < songsPerRoundCount
          "
          class="small text-warning"
        >
          <i class="bi bi-info-circle me-1"></i>
          Playlist has {{ getPlaylistTrackCount(getPerRoundConfig(rIdx)) }} songs; Round
          {{ rIdx }} will cap cleanly to {{ getPlaylistTrackCount(getPerRoundConfig(rIdx)) }}
          songs.
        </div>
      </div>
    </div>
  </div>
</template>
