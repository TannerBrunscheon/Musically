import type { HubInvokeFn } from '@/services/hub/hubContracts';
import type {
  MatchEventSettingsDto,
  RoomOptionsDto,
  RoundThemeConfigDto,
  ThemeGuessDto,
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

    updateRoundThemeConfig: (
      roomCode: string,
      hostToken: string,
      gameRoundNumber: number,
      config: RoundThemeConfigDto,
    ): Promise<RoundThemeConfigDto> =>
      invoke<RoundThemeConfigDto>('UpdateRoundThemeConfig', roomCode, hostToken, gameRoundNumber, config),

    updateRoundSongDuration: (
      roomCode: string,
      hostToken: string,
      gameRoundNumber: number,
      songDurationSecondsOverride: number | null,
    ): Promise<number | null> =>
      invoke<number | null>(
        'UpdateRoundSongDuration',
        roomCode,
        hostToken,
        gameRoundNumber,
        songDurationSecondsOverride,
      ),

    getHostThemeGuesses: (
      roomCode: string,
      hostToken: string,
      gameRoundNumber: number,
    ): Promise<ThemeGuessDto[]> =>
      invoke<ThemeGuessDto[]>('GetHostThemeGuesses', roomCode, hostToken, gameRoundNumber),

    selectThemeWinner: (
      roomCode: string,
      hostToken: string,
      guessId: string,
    ): Promise<ThemeGuessDto> =>
      invoke<ThemeGuessDto>('SelectThemeWinner', roomCode, hostToken, guessId),

    unselectThemeWinner: (
      roomCode: string,
      hostToken: string,
      guessId: string,
    ): Promise<ThemeGuessDto> =>
      invoke<ThemeGuessDto>('UnselectThemeWinner', roomCode, hostToken, guessId),
  };
}
