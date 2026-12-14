import { computed, ref, type Ref } from 'vue';
import { gameHubClient } from '@/services/gameHubClient';
import {
  type PlayerSummaryDto,
  type RoomScoreboardsDto,
  RoomStatus,
  type RoundSummaryInfo,
  type SummaryDetailsDto,
} from '@/types/game';

/**
 * Shared reactive scoreboard & summary state for both Host and Player room views.
 * Keeps SignalR broadcast previews (< 4 KB) synced while fetching full uncapped boards directly from Caller.
 */
export function useScoreboards(options: {
  roomCode: Ref<string | null>;
  status: Ref<RoomStatus>;
  gameRoundNumber: Ref<number>;
  roundNumber: Ref<number>;
  songNumber: Ref<number>;
  topPlayers: Ref<PlayerSummaryDto[]>;
  finalStandings: Ref<PlayerSummaryDto[]>;
}) {
  const roundSummary = ref<RoundSummaryInfo | null>(null);
  const stageSummary = ref<SummaryDetailsDto | null>(null);
  const fullScoreboards = ref<RoomScoreboardsDto | null>(null);

  const primaryBoardTitle = computed(
    () =>
      fullScoreboards.value?.primaryTitle ??
      stageSummary.value?.primaryTitle ??
      (options.status.value === RoomStatus.SongSummary
        ? `Song ${options.songNumber.value || 1} Results`
        : `Round ${options.gameRoundNumber.value || options.roundNumber.value} Results`),
  );

  const secondaryBoardTitle = computed(
    () =>
      fullScoreboards.value?.secondaryTitle ??
      stageSummary.value?.secondaryTitle ??
      (options.status.value === RoomStatus.SongSummary
        ? `Round ${options.gameRoundNumber.value || 1} Standings`
        : 'Overall Game Standings'),
  );

  const primaryBoardPlayers = computed<PlayerSummaryDto[]>(
    () =>
      fullScoreboards.value?.primaryLeaderboard ??
      stageSummary.value?.primaryTop ??
      roundSummary.value?.leaderboard ??
      options.topPlayers.value,
  );

  const secondaryBoardPlayers = computed<PlayerSummaryDto[]>(
    () =>
      fullScoreboards.value?.secondaryLeaderboard ??
      stageSummary.value?.secondaryTop ??
      (options.finalStandings.value.length > 0
        ? options.finalStandings.value
        : options.topPlayers.value),
  );

  async function fetchFullScoreboards(): Promise<void> {
    if (!options.roomCode.value) {
      return;
    }
    try {
      fullScoreboards.value = await gameHubClient.player.getRoomScoreboards(options.roomCode.value);
    } catch {
      // Keep broadcast preview fallback when direct fetch transiently fails.
    }
  }

  function applySummaryDetails(details: SummaryDetailsDto | null | undefined): void {
    if (!details) {
      return;
    }
    stageSummary.value = details;
    roundSummary.value = {
      roundId: details.roundId,
      title: details.songTitle,
      artist: details.songArtist,
      albumArtUrl: details.albumArtUrl,
      leaderboard: details.primaryTop,
    };
  }

  function clearScoreboards(): void {
    roundSummary.value = null;
    stageSummary.value = null;
    fullScoreboards.value = null;
  }

  return {
    roundSummary,
    stageSummary,
    fullScoreboards,
    primaryBoardTitle,
    secondaryBoardTitle,
    primaryBoardPlayers,
    secondaryBoardPlayers,
    fetchFullScoreboards,
    applySummaryDetails,
    clearScoreboards,
  };
}
