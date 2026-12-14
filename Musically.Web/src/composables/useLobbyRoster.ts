import { ref, type Ref } from 'vue';
import { gameHubClient } from '@/services/gameHubClient';
import { type PlayerSummaryDto, RoomStatus } from '@/types/game';

export const LOBBY_PAGE_SIZE = 10;

/**
 * Coordinates paginated Host lobby player roster fetches with stale-response cancellation.
 */
export function useLobbyRoster(
  roomCode: Ref<string | null>,
  status: Ref<RoomStatus>,
  activePlayerCount: Ref<number>,
) {
  const lobbyPlayersPage = ref<PlayerSummaryDto[]>([]);
  const lobbyPage = ref(1);
  const lobbyTotalPages = ref(1);
  const lobbyPlayersLoaded = ref(false);
  let requestSeq = 0;

  async function loadLobbyPlayersPage(requestedPage = lobbyPage.value): Promise<void> {
    if (!roomCode.value || status.value !== RoomStatus.Lobby) {
      return;
    }

    const targetPage = Math.max(1, requestedPage);
    lobbyPage.value = targetPage;
    const seq = ++requestSeq;

    try {
      const pageResult = await gameHubClient.moderation.getRoomPlayersPage(
        roomCode.value,
        targetPage,
        LOBBY_PAGE_SIZE,
      );
      if (seq !== requestSeq || status.value !== RoomStatus.Lobby || !roomCode.value) {
        return;
      }

      lobbyPlayersPage.value = pageResult.players;
      lobbyPage.value = pageResult.page;
      lobbyTotalPages.value = pageResult.totalPages;
      lobbyPlayersLoaded.value = true;
      activePlayerCount.value = pageResult.totalCount;
    } catch {
      // Keep snapshot top roster while reconnecting.
    }
  }

  function resetLobbyRoster(): void {
    requestSeq += 1;
    lobbyPage.value = 1;
    lobbyTotalPages.value = 1;
    lobbyPlayersPage.value = [];
    lobbyPlayersLoaded.value = false;
  }

  return {
    lobbyPlayersPage,
    lobbyPage,
    lobbyTotalPages,
    lobbyPlayersLoaded,
    loadLobbyPlayersPage,
    resetLobbyRoster,
  };
}
