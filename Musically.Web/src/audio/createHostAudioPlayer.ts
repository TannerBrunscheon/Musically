import { Html5AudioPlayer } from '@/audio/local/Html5AudioPlayer';
import { SpotifyWebPlaybackPlayer } from '@/audio/spotify/SpotifyWebPlaybackPlayer';
import type { IHostAudioPlayer } from '@/audio/types';
import type { MusicProviderType } from '@/types/game';

/**
 * Creates a provider-specific `IHostAudioPlayer` implementation.
 */
export function createHostAudioPlayer(providerType: MusicProviderType = 'local'): IHostAudioPlayer {
  if (providerType === 'spotify') {
    return new SpotifyWebPlaybackPlayer();
  }
  return new Html5AudioPlayer();
}
