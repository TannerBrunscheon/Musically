import { fetchJson, normalizeRoomCode } from '@/utils/sessionStorage';

const MUSIC_ADJECTIVES = [
  'Vinyl',
  'Treble',
  'Bass',
  'Synth',
  'Disco',
  'Tempo',
  'Jazz',
  'Indie',
  'Funky',
  'Chord',
  'Echo',
  'Reverb',
  'Groove',
  'Stereo',
  'Acoustic',
  'Riff',
  'HiHat',
  'Chorus',
  'Soulful',
  'Velvet',
  'Electric',
  'Neon',
  'LoFi',
  'Rhythm',
];

const MUSIC_NOUNS = [
  'Fox',
  'Wolf',
  'Otter',
  'Owl',
  'Duck',
  'Tiger',
  'Hawk',
  'Bear',
  'Lynx',
  'Frog',
  'Koala',
  'Hare',
  'Eagle',
  'Badger',
  'Raven',
  'Panda',
  'Falcon',
  'Finch',
  'Viper',
  'Comet',
  'Penguin',
  'Maestro',
  'DJ',
  'Drummer',
];

interface SuggestUsernameResponse {
  username: string;
}

export function generateLocalMusicGuestName(): string {
  const adj = MUSIC_ADJECTIVES[Math.floor(Math.random() * MUSIC_ADJECTIVES.length)] ?? 'Vinyl';
  const noun = MUSIC_NOUNS[Math.floor(Math.random() * MUSIC_NOUNS.length)] ?? 'Fox';
  return `${adj}${noun}`;
}

export async function fetchSuggestedGuestUsername(roomCode?: string): Promise<string> {
  if (typeof globalThis.fetch !== 'function') {
    return generateLocalMusicGuestName();
  }

  try {
    const normalized = roomCode ? normalizeRoomCode(roomCode) : '';
    const query = normalized ? `?roomCode=${encodeURIComponent(normalized)}` : '';
    const res = await fetchJson<SuggestUsernameResponse>(`/api/profile/suggest-username${query}`);
    if (res && typeof res.username === 'string' && res.username.trim()) {
      return res.username.trim();
    }
  } catch {
    // Fall back cleanly to local music-themed name generator if offline or in unit tests.
  }

  return generateLocalMusicGuestName();
}
