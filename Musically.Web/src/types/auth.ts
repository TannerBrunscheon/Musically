export interface AuthUser {
  userId: string | null;
  displayName: string;
  avatarUrl: string | null;
  isAdmin: boolean;
}

export type AuthMeResponse =
  | { authenticated: false }
  | ({ authenticated: true } & AuthUser);

export interface LogoutResponse {
  loggedOut: boolean;
  endSessionUrl: string | null;
}

export interface UserProfile {
  userId: string;
  email: string | null;
  displayName: string;
  avatarUrl: string | null;
  isAdmin: boolean;
}

export interface UpdateProfileRequest {
  displayName: string;
}

export interface PlayerStats {
  gamesPlayed: number;
  roundsSolved: number;
  totalPoints: number;
  averageSolveTimeMs: number;
  matchWins?: number;
  firstPlaceFinishes?: number;
  avgPointsPerGuessedSong?: number;
}

export interface ClaimGuestRequest {
  playerSessionId: string;
  adoptGuestDisplayName?: boolean;
}

export interface ClaimGuestResponse {
  claimedRooms: number;
  claimedRoundResults: number;
  displayName?: string | null;
}

export type MusicProviderType = 'local' | 'spotify' | (string & {});

export interface MusicProviderInfo {
  providerType: MusicProviderType;
  displayName: string;
  configured: boolean;
  connected: boolean;
}

export interface SpotifyPlaylistSummary {
  id: string;
  name: string;
  trackCount: number;
  imageUrl?: string | null;
  ownerName?: string | null;
}

