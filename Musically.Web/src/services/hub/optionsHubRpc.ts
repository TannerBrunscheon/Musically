import type { HubInvokeFn } from '@/services/hub/hubContracts';
import type {
  MatchEventSettingsDto,
  RoomOptionsDto,
  UpdateRoomOptionsInputDto,
} from '@/types/game';

export function createOptionsHubRpc(invoke: HubInvokeFn) {
  return {
    updateRoomOptions: (
      roomCode: string,
      hostToken: string,
      options: UpdateRoomOptionsInputDto,
    ): Promise<RoomOptionsDto> =>
      invoke<RoomOptionsDto>('UpdateRoomOptions', roomCode, hostToken, options),

    updateMatchSettings: (
      roomCode: string,
      hostToken: string,
      matchSettings: MatchEventSettingsDto,
    ): Promise<MatchEventSettingsDto> =>
      invoke<MatchEventSettingsDto>('UpdateMatchSettings', roomCode, hostToken, matchSettings),
  };
}
