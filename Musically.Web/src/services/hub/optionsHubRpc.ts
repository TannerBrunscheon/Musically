import type { HubInvokeFn } from '@/services/hub/hubContracts';
import type { RoomOptionsDto, UpdateRoomOptionsInputDto } from '@/types/game';

export function createOptionsHubRpc(invoke: HubInvokeFn) {
  return {
    updateRoomOptions: (
      roomCode: string,
      hostToken: string,
      options: UpdateRoomOptionsInputDto,
    ): Promise<RoomOptionsDto> =>
      invoke<RoomOptionsDto>('UpdateRoomOptions', roomCode, hostToken, options),
  };
}
