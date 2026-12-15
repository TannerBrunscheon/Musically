import type { HubInvokeFn } from '@/services/hub/hubContracts';
import type {
  ActiveHostRoomDto,
  CreateRoomResultDto,
  DisplayTokenResultDto,
  MusicProviderType,
  RoundConfigInputDto,
  ScoringMode,
} from '@/types/game';
import {
  DEFAULT_GAME_ROUNDS,
  DEFAULT_SONGS_PER_ROUND,
  DEFAULT_TOTAL_ROUNDS,
} from '@/utils/maskUtils';

export function createHostHubRpc(invoke: HubInvokeFn) {
  return {
    getActiveHostRoom: (): Promise<ActiveHostRoomDto | null> =>
      invoke<ActiveHostRoomDto | null>('GetActiveHostRoom'),

    closeOpenHostRoom: (roomCode: string): Promise<void> =>
      invoke<void>('CloseOpenHostRoom', roomCode),

    createRoom: (
      hostName: string,
      totalRounds = DEFAULT_TOTAL_ROUNDS,
      providerType: MusicProviderType = 'local',
      externalPlaylistId: string | null = null,
    ): Promise<CreateRoomResultDto> =>
      invoke<CreateRoomResultDto>(
        'CreateRoom',
        hostName,
        totalRounds,
        providerType,
        externalPlaylistId,
      ),

    createGameRoom: (
      hostName: string,
      totalRounds = DEFAULT_GAME_ROUNDS,
      songsPerRound = DEFAULT_SONGS_PER_ROUND,
      providerType: MusicProviderType = 'local',
      externalPlaylistId: string | null = null,
      roundConfigs: RoundConfigInputDto[] | null = null,
      scoringMode: ScoringMode = 0,
      replaceExistingRoom = false,
    ): Promise<CreateRoomResultDto> =>
      invoke<CreateRoomResultDto>(
        replaceExistingRoom ? 'ReplaceAndCreateGameRoom' : 'CreateGameRoom',
        hostName,
        totalRounds,
        songsPerRound,
        providerType,
        externalPlaylistId,
        roundConfigs,
        scoringMode,
      ),

    joinRoomAsHost: (roomCode: string, hostToken: string): Promise<void> =>
      invoke<void>('JoinRoomAsHost', roomCode, hostToken),

    recoverHostToken: (roomCode: string): Promise<CreateRoomResultDto> =>
      invoke<CreateRoomResultDto>('RecoverHostToken', roomCode),

    getDisplayToken: (roomCode: string, hostToken: string): Promise<DisplayTokenResultDto> =>
      invoke<DisplayTokenResultDto>('GetDisplayToken', roomCode, hostToken),

    regenerateDisplayToken: (roomCode: string, hostToken: string): Promise<DisplayTokenResultDto> =>
      invoke<DisplayTokenResultDto>('RegenerateDisplayToken', roomCode, hostToken),

    startNextRound: (roomCode: string, hostToken: string): Promise<void> =>
      invoke<void>('StartNextRound', roomCode, hostToken),

    startNextSong: (roomCode: string, hostToken: string): Promise<void> =>
      invoke<void>('StartNextSong', roomCode, hostToken),

    completeScoreboardReveal: (roomCode: string, hostToken: string): Promise<void> =>
      invoke<void>('CompleteScoreboardReveal', roomCode, hostToken),

    confirmPlaybackStarted: (roomCode: string, hostToken: string, roundId: string): Promise<void> =>
      invoke<void>('ConfirmPlaybackStarted', roomCode, hostToken, roundId),

    pausePlayback: (roomCode: string, hostToken: string, roundId: string): Promise<void> =>
      invoke<void>('PausePlayback', roomCode, hostToken, roundId),

    skipCurrentSong: (roomCode: string, hostToken: string, roundId: string): Promise<void> =>
      invoke<void>('SkipCurrentSong', roomCode, hostToken, roundId),

    resumePlayback: (
      roomCode: string,
      hostToken: string,
      roundId: string,
      audioCurrentTimeMs: number,
    ): Promise<void> =>
      invoke<void>(
        'ResumePlayback',
        roomCode,
        hostToken,
        roundId,
        Math.max(0, Math.round(audioCurrentTimeMs)),
      ),

    syncPlaybackTime: (
      roomCode: string,
      hostToken: string,
      roundId: string,
      audioCurrentTimeMs: number,
    ): Promise<void> =>
      invoke<void>(
        'SyncPlaybackTime',
        roomCode,
        hostToken,
        roundId,
        Math.max(0, Math.round(audioCurrentTimeMs)),
      ),

    finishGame: (roomCode: string, hostToken: string): Promise<void> =>
      invoke<void>('FinishGame', roomCode, hostToken),
  };
}
