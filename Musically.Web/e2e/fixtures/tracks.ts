/**
 * Matches local-only seeded tracks in Musically.Database/seeds/R__local_seed.sql.
 */
export interface SeededTrack {
  cleanTitle: string;
  artistName: string;
}

export const SEEDED_LOCAL_TRACKS: readonly SeededTrack[] = [
  { cleanTitle: 'Midnight Skyline', artistName: 'Sample Quartet' },
  { cleanTitle: 'Golden Hour Drive', artistName: 'The Neon Pines' },
  { cleanTitle: 'Electric Harbor', artistName: 'harborline' },
  { cleanTitle: 'Paper Lanterns', artistName: 'glass & cedar' },
  { cleanTitle: 'Starlight Boulevard', artistName: 'Echo Valley' },
];

export function matchSeededTrack(rawText: string): SeededTrack | undefined {
  const lower = rawText.toLowerCase();
  return SEEDED_LOCAL_TRACKS.find(
    (t) =>
      lower.includes(t.cleanTitle.toLowerCase()) ||
      lower.includes(t.artistName.toLowerCase()),
  );
}
