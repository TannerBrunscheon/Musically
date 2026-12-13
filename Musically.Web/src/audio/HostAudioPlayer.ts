export {
  enumerateAudioOutputDevices,
  supportsHtml5AudioOutputSelection,
} from '@/audio/audioDevices';
export { createHostAudioPlayer } from '@/audio/createHostAudioPlayer';
export { Html5AudioPlayer, SILENT_WAV_DATA_URI } from '@/audio/local/Html5AudioPlayer';
export { SpotifyWebPlaybackPlayer } from '@/audio/spotify/SpotifyWebPlaybackPlayer';
export {
  defaultStartSpotifyPlayback,
  fetchSpotifyAccessToken,
  isSpotifyDrmSupported,
} from '@/audio/spotify/spotifyApi';
export {
  SpotifyPlaybackApiError,
  type SpotifyPlaybackState,
  type SpotifyPlayerOptions,
  type SpotifySdkConstructor,
  type SpotifySdkPlayer,
  type SpotifyTokenResponse,
} from '@/audio/spotify/spotifyTypes';
export {
  DEFAULT_FADE_OUT_MS,
  type HostAudioCallbacks,
  type IHostAudioPlayer,
} from '@/audio/types';
