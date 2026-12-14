import type { HubInvokeFn } from '@/services/hub/hubContracts';
import type {
  ModerationPlayerDto,
  ModerationRosterPageDto,
  RoomPlayersPageDto,
} from '@/types/game';

export function createModerationHubRpc(invoke: HubInvokeFn) {
  return {
    getRoomPlayersPage: (
      roomCode: string,
      page = 1,
      pageSize = 10,
    ): Promise<RoomPlayersPageDto> =>
      invoke<RoomPlayersPageDto>('GetRoomPlayersPage', roomCode, page, pageSize),

    getModerationRoster: (
      roomCode: string,
      hostToken: string,
      search: string | null = null,
      page = 1,
      pageSize = 20,
    ): Promise<ModerationRosterPageDto> =>
      invoke<ModerationRosterPageDto>(
        'GetModerationRoster',
        roomCode,
        hostToken,
        search,
        page,
        pageSize,
      ),

    adjustPlayerScore: (
      roomCode: string,
      hostToken: string,
      playerId: string,
      gameRoundNumber: number,
      deltaPoints: number,
      reason: string | null = null,
    ): Promise<ModerationPlayerDto> =>
      invoke<ModerationPlayerDto>(
        'AdjustPlayerScore',
        roomCode,
        hostToken,
        playerId,
        gameRoundNumber,
        Math.round(deltaPoints),
        reason,
      ),

    kickPlayer: (
      roomCode: string,
      hostToken: string,
      playerId: string,
      reason: string | null = null,
    ): Promise<void> =>
      invoke<void>('KickPlayer', roomCode, hostToken, playerId, reason),
  };
}
