import type { HubInvokeFn } from '@/services/hub/hubContracts';
import type {
  RaffleDrawPublicDto,
  RoomPlayersPageDto,
  RoomScoreboardsDto,
} from '@/types/game';

export function createPlayerAndStageHubRpc(invoke: HubInvokeFn) {
  return {
    joinRoomAsDisplay: (roomCode: string, displayToken: string): Promise<void> =>
      invoke<void>('JoinRoomAsDisplay', roomCode, displayToken),

    getDisplayPlayersPage: (
      roomCode: string,
      displayToken: string,
      page = 1,
      pageSize = 10,
    ): Promise<RoomPlayersPageDto> =>
      invoke<RoomPlayersPageDto>('GetDisplayPlayersPage', roomCode, displayToken, page, pageSize),

    joinRoomAsPlayer: (
      roomCode: string,
      playerSessionId: string,
      displayName: string,
    ): Promise<void> =>
      invoke<void>('JoinRoomAsPlayer', roomCode, playerSessionId, displayName),

    getRoomScoreboards: (roomCode: string): Promise<RoomScoreboardsDto> =>
      invoke<RoomScoreboardsDto>('GetRoomScoreboards', roomCode),

    submitGuess: (
      roomCode: string,
      playerSessionId: string,
      roundId: string,
      guessText: string,
    ): Promise<void> =>
      invoke<void>('SubmitGuess', roomCode, playerSessionId, roundId, guessText),

    passCurrentSong: (
      roomCode: string,
      playerSessionId: string,
      roundId: string,
    ): Promise<boolean> =>
      invoke<boolean>('PassCurrentSong', roomCode, playerSessionId, roundId),

    claimRaffleTicket: (
      roomCode: string,
      playerSessionId: string,
      ticketNumber: number,
    ): Promise<RaffleDrawPublicDto> =>
      invoke<RaffleDrawPublicDto>('ClaimRaffleTicket', roomCode, playerSessionId, ticketNumber),
  };
}
