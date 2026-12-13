import type { HubInvokeFn } from '@/services/hub/hubContracts';
import type { RoomOptionsDto, UpdateRoomOptionsInputDto } from '@/types/game';
import { DEFAULT_SUMMARY_DURATION_MS } from '@/utils/maskUtils';

export function createOptionsHubRpc(invoke: HubInvokeFn) {
  return {
    setAutoAdvance: (
      roomCode: string,
      hostToken: string,
      enabled: boolean,
      summaryDurationMs = DEFAULT_SUMMARY_DURATION_MS,
    ): Promise<void> =>
      invoke<void>(
        'SetAutoAdvance',
        roomCode,
        hostToken,
        enabled,
        Math.round(summaryDurationMs),
      ),

    updateRoomOptions: (
      roomCode: string,
      hostToken: string,
      options: UpdateRoomOptionsInputDto,
    ): Promise<RoomOptionsDto> =>
      invoke<RoomOptionsDto>('UpdateRoomOptions', roomCode, hostToken, options),
  };
}
