import type {
  ProfileSeasonTrophyDto,
  SeasonDetailDto,
  SeasonOverviewDto,
  SeasonRulesDto,
  SeasonSummaryDto,
} from '@/types/seasons';

const JSON_HEADERS: Record<string, string> = {
  'Content-Type': 'application/json',
  'X-Requested-With': 'XMLHttpRequest',
};

async function readJson<T>(response: Response): Promise<T> {
  if (!response.ok) {
    let message = `Request failed (${response.status})`;
    try {
      const payload = (await response.json()) as { message?: string; error?: string };
      message = payload.message ?? payload.error ?? message;
    } catch {
      // Keep fallback message
    }
    throw new Error(message);
  }
  return (await response.json()) as T;
}

export const seasonsApi = {
  async getOverview(slug: string): Promise<SeasonOverviewDto> {
    const res = await fetch(`/api/leagues/${encodeURIComponent(slug)}/seasons/overview`, {
      credentials: 'include',
    });
    return readJson<SeasonOverviewDto>(res);
  },

  async listSeasons(slug: string): Promise<SeasonSummaryDto[]> {
    const res = await fetch(`/api/leagues/${encodeURIComponent(slug)}/seasons`, {
      credentials: 'include',
    });
    return readJson<SeasonSummaryDto[]>(res);
  },

  async getSeasonDetail(slug: string, seasonId: string): Promise<SeasonDetailDto> {
    const res = await fetch(
      `/api/leagues/${encodeURIComponent(slug)}/seasons/${encodeURIComponent(seasonId)}`,
      { credentials: 'include' },
    );
    return readJson<SeasonDetailDto>(res);
  },

  async updateDefaultRules(slug: string, defaultSeasonRules: SeasonRulesDto): Promise<SeasonRulesDto> {
    const res = await fetch(`/api/leagues/${encodeURIComponent(slug)}/seasons/default-rules`, {
      method: 'PUT',
      credentials: 'include',
      headers: JSON_HEADERS,
      body: JSON.stringify({ defaultSeasonRules }),
    });
    return readJson<SeasonRulesDto>(res);
  },

  async createSeason(
    slug: string,
    input: {
      name?: string;
      rules?: SeasonRulesDto;
      startsAtUtc?: string | null;
      endsAtUtc?: string | null;
      targetWeeks?: number | null;
      backfillExistingMatches?: boolean;
    },
  ): Promise<SeasonDetailDto> {
    const res = await fetch(`/api/leagues/${encodeURIComponent(slug)}/seasons`, {
      method: 'POST',
      credentials: 'include',
      headers: JSON_HEADERS,
      body: JSON.stringify(input),
    });
    return readJson<SeasonDetailDto>(res);
  },

  async updateSeasonRules(
    slug: string,
    seasonId: string,
    input: {
      name?: string;
      rules?: SeasonRulesDto;
      startsAtUtc?: string | null;
      endsAtUtc?: string | null;
      targetWeeks?: number | null;
    },
  ): Promise<SeasonSummaryDto> {
    const res = await fetch(
      `/api/leagues/${encodeURIComponent(slug)}/seasons/${encodeURIComponent(seasonId)}/rules`,
      {
        method: 'PATCH',
        credentials: 'include',
        headers: JSON_HEADERS,
        body: JSON.stringify(input),
      },
    );
    return readJson<SeasonSummaryDto>(res);
  },

  async activateSeason(slug: string, seasonId: string): Promise<SeasonSummaryDto> {
    const res = await fetch(
      `/api/leagues/${encodeURIComponent(slug)}/seasons/${encodeURIComponent(seasonId)}/activate`,
      {
        method: 'POST',
        credentials: 'include',
        headers: JSON_HEADERS,
      },
    );
    return readJson<SeasonSummaryDto>(res);
  },

  async archiveSeason(slug: string, seasonId: string): Promise<SeasonSummaryDto> {
    const res = await fetch(
      `/api/leagues/${encodeURIComponent(slug)}/seasons/${encodeURIComponent(seasonId)}/archive`,
      {
        method: 'POST',
        credentials: 'include',
        headers: JSON_HEADERS,
      },
    );
    return readJson<SeasonSummaryDto>(res);
  },

  async registerRoster(slug: string, seasonId: string, teamId?: string): Promise<void> {
    const res = await fetch(
      `/api/leagues/${encodeURIComponent(slug)}/seasons/${encodeURIComponent(seasonId)}/register`,
      {
        method: 'POST',
        credentials: 'include',
        headers: JSON_HEADERS,
        body: JSON.stringify({ teamId: teamId ?? null }),
      },
    );
    await readJson(res);
  },

  async voidMatch(slug: string, roomCode: string, reason?: string): Promise<void> {
    const res = await fetch(
      `/api/leagues/${encodeURIComponent(slug)}/matches/${encodeURIComponent(roomCode)}/void`,
      {
        method: 'POST',
        credentials: 'include',
        headers: JSON_HEADERS,
        body: JSON.stringify({ reason: reason?.trim() || null }),
      },
    );
    await readJson(res);
  },

  async restoreMatch(slug: string, roomCode: string): Promise<void> {
    const res = await fetch(
      `/api/leagues/${encodeURIComponent(slug)}/matches/${encodeURIComponent(roomCode)}/restore`,
      {
        method: 'POST',
        credentials: 'include',
        headers: JSON_HEADERS,
      },
    );
    await readJson(res);
  },

  async getMyTrophies(): Promise<ProfileSeasonTrophyDto[]> {
    const res = await fetch('/api/profile/me/trophies', { credentials: 'include' });
    return readJson<ProfileSeasonTrophyDto[]>(res);
  },
};
