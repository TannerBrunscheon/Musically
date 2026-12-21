import type { HubInvokeFn } from '@/services/hub/hubContracts';
import type {
  MusicProviderType,
  PlaylistTrackOptionDto,
  RoomQueueDto,
} from '@/types/game';

export function createQueueHubRpc(invoke: HubInvokeFn) {
  return {
    getUpcomingQueue: (roomCode: string, hostToken: string): Promise<RoomQueueDto> =>
      invoke<RoomQueueDto>('GetUpcomingQueue', roomCode, hostToken),

    searchRoundPlaylistTracks: (
      roomCode: string,
      hostToken: string,
      gameRoundNumber: number,
      query: string | null = null,
      limit = 25,
    ): Promise<PlaylistTrackOptionDto[]> =>
      invoke<PlaylistTrackOptionDto[]>(
        'SearchRoundPlaylistTracks',
        roomCode,
        hostToken,
        gameRoundNumber,
        query,
        limit,
      ),

    reorderRoundQueue: (
      roomCode: string,
      hostToken: string,
      gameRoundNumber: number,
      orderedUpcomingTrackIds: string[],
    ): Promise<RoomQueueDto> =>
      invoke<RoomQueueDto>(
        'ReorderRoundQueue',
        roomCode,
        hostToken,
        gameRoundNumber,
        orderedUpcomingTrackIds,
      ),

    replaceQueuedTrack: (
      roomCode: string,
      hostToken: string,
      gameRoundNumber: number,
      songNumber: number,
      replacementTrackId: string,
    ): Promise<RoomQueueDto> =>
      invoke<RoomQueueDto>(
        'ReplaceQueuedTrack',
        roomCode,
        hostToken,
        gameRoundNumber,
        songNumber,
        replacementTrackId,
      ),

    addTrackToRoundQueue: (
      roomCode: string,
      hostToken: string,
      gameRoundNumber: number,
      trackId: string,
    ): Promise<RoomQueueDto> =>
      invoke<RoomQueueDto>('AddTrackToRoundQueue', roomCode, hostToken, gameRoundNumber, trackId),

    removeQueuedTrack: (
      roomCode: string,
      hostToken: string,
      gameRoundNumber: number,
      songNumber: number,
    ): Promise<RoomQueueDto> =>
      invoke<RoomQueueDto>('RemoveQueuedTrack', roomCode, hostToken, gameRoundNumber, songNumber),

    setRoundSongCount: (
      roomCode: string,
      hostToken: string,
      gameRoundNumber: number,
      targetSongCount: number,
    ): Promise<RoomQueueDto> =>
      invoke<RoomQueueDto>(
        'SetRoundSongCount',
        roomCode,
        hostToken,
        gameRoundNumber,
        Math.round(targetSongCount),
      ),

    shuffleRoundQueue: (
      roomCode: string,
      hostToken: string,
      gameRoundNumber: number,
    ): Promise<RoomQueueDto> =>
      invoke<RoomQueueDto>('ShuffleRoundQueue', roomCode, hostToken, gameRoundNumber),

    updateRoundPlaylist: (
      roomCode: string,
      hostToken: string,
      gameRoundNumber: number,
      providerType: MusicProviderType,
      externalPlaylistId: string | null,
      playlistName: string | null,
    ): Promise<RoomQueueDto> =>
      invoke<RoomQueueDto>(
        'UpdateRoundPlaylist',
        roomCode,
        hostToken,
        gameRoundNumber,
        providerType,
        externalPlaylistId,
        playlistName,
      ),

    addGameRound: (
      roomCode: string,
      hostToken: string,
      providerType: MusicProviderType,
      externalPlaylistId: string | null,
      playlistName: string | null,
      songCount: number,
    ): Promise<RoomQueueDto> =>
      invoke<RoomQueueDto>(
        'AddGameRound',
        roomCode,
        hostToken,
        providerType,
        externalPlaylistId,
        playlistName,
        Math.round(songCount),
      ),

    removeGameRound: (
      roomCode: string,
      hostToken: string,
      gameRoundNumber: number,
    ): Promise<RoomQueueDto> =>
      invoke<RoomQueueDto>('RemoveGameRound', roomCode, hostToken, gameRoundNumber),
  };
}
