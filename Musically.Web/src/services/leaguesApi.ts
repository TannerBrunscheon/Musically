import type { RoomOptionsDto } from '@/types/game';
import type {
  CreatedLeagueHostInviteDto,
  LeagueDetailDto,
  LeagueHostInviteDto,
  LeagueHostLookupDto,
  LeagueMemberDto,
  LeagueRecentMatchDto,
  LeagueSettingsDto,
  LeagueStandingsResponseDto,
  LeagueSummaryDto,
  LeagueTeamDto,
  LeagueLeaveTeamResultDto,
  LeagueTeamRole,
} from '@/types/leagues';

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
      // Keep default status message
    }
    throw new Error(message);
  }
  return (await response.json()) as T;
}

export const leaguesApi = {
  async listMine(): Promise<LeagueSummaryDto[]> {
    const res = await fetch('/api/leagues', { credentials: 'include' });
    return readJson<LeagueSummaryDto[]>(res);
  },

  async getBySlug(slug: string): Promise<LeagueDetailDto> {
    const res = await fetch(`/api/leagues/${encodeURIComponent(slug)}`, { credentials: 'include' });
    return readJson<LeagueDetailDto>(res);
  },

  async create(input: {
    name: string;
    slug?: string;
    settings?: LeagueSettingsDto;
    defaultRules?: RoomOptionsDto;
  }): Promise<LeagueDetailDto> {
    const res = await fetch('/api/leagues', {
      method: 'POST',
      credentials: 'include',
      headers: JSON_HEADERS,
      body: JSON.stringify(input),
    });
    return readJson<LeagueDetailDto>(res);
  },

  async updateSettings(slug: string, name: string, settings: LeagueSettingsDto): Promise<LeagueDetailDto> {
    const res = await fetch(`/api/leagues/${encodeURIComponent(slug)}/settings`, {
      method: 'PATCH',
      credentials: 'include',
      headers: JSON_HEADERS,
      body: JSON.stringify({ name, settings }),
    });
    return readJson<LeagueDetailDto>(res);
  },

  async updateDefaultRules(slug: string, defaultRules: RoomOptionsDto): Promise<LeagueDetailDto> {
    const res = await fetch(`/api/leagues/${encodeURIComponent(slug)}/default-rules`, {
      method: 'PUT',
      credentials: 'include',
      headers: JSON_HEADERS,
      body: JSON.stringify({ defaultRules }),
    });
    return readJson<LeagueDetailDto>(res);
  },

  async listMembers(slug: string): Promise<LeagueMemberDto[]> {
    const res = await fetch(`/api/leagues/${encodeURIComponent(slug)}/members`, { credentials: 'include' });
    return readJson<LeagueMemberDto[]>(res);
  },

  async lookupUserExact(slug: string, query: string): Promise<LeagueHostLookupDto> {
    const res = await fetch(
      `/api/leagues/${encodeURIComponent(slug)}/members/lookup?q=${encodeURIComponent(query)}`,
      { credentials: 'include' },
    );
    return readJson<LeagueHostLookupDto>(res);
  },

  async connectHost(slug: string, userId: string): Promise<LeagueMemberDto[]> {
    const res = await fetch(`/api/leagues/${encodeURIComponent(slug)}/members`, {
      method: 'POST',
      credentials: 'include',
      headers: JSON_HEADERS,
      body: JSON.stringify({ userId }),
    });
    return readJson<LeagueMemberDto[]>(res);
  },

  async removeHost(slug: string, userId: string): Promise<void> {
    const res = await fetch(
      `/api/leagues/${encodeURIComponent(slug)}/members/${encodeURIComponent(userId)}`,
      {
        method: 'DELETE',
        credentials: 'include',
        headers: { 'X-Requested-With': 'XMLHttpRequest' },
      },
    );
    if (!res.ok) {
      await readJson(res);
    }
  },

  async listInvites(slug: string): Promise<LeagueHostInviteDto[]> {
    const res = await fetch(`/api/leagues/${encodeURIComponent(slug)}/invites`, { credentials: 'include' });
    return readJson<LeagueHostInviteDto[]>(res);
  },

  async createInvite(slug: string, email?: string, expiresInDays = 7): Promise<CreatedLeagueHostInviteDto> {
    const res = await fetch(`/api/leagues/${encodeURIComponent(slug)}/invites`, {
      method: 'POST',
      credentials: 'include',
      headers: JSON_HEADERS,
      body: JSON.stringify({ email: email?.trim() || null, expiresInDays }),
    });
    return readJson<CreatedLeagueHostInviteDto>(res);
  },

  async revokeInvite(slug: string, inviteId: string): Promise<void> {
    const res = await fetch(
      `/api/leagues/${encodeURIComponent(slug)}/invites/${encodeURIComponent(inviteId)}`,
      {
        method: 'DELETE',
        credentials: 'include',
        headers: { 'X-Requested-With': 'XMLHttpRequest' },
      },
    );
    if (!res.ok) {
      await readJson(res);
    }
  },

  async acceptInvite(token: string): Promise<{ leagueSlug: string; leagueId: string }> {
    const res = await fetch('/api/leagues/invites/accept', {
      method: 'POST',
      credentials: 'include',
      headers: JSON_HEADERS,
      body: JSON.stringify({ token }),
    });
    return readJson<{ leagueSlug: string; leagueId: string }>(res);
  },

  async listTeams(slug: string): Promise<LeagueTeamDto[]> {
    const res = await fetch(`/api/leagues/${encodeURIComponent(slug)}/teams`, { credentials: 'include' });
    return readJson<LeagueTeamDto[]>(res);
  },

  async createTeam(slug: string, name: string, joinAsCaptain = true): Promise<LeagueTeamDto> {
    const res = await fetch(`/api/leagues/${encodeURIComponent(slug)}/teams`, {
      method: 'POST',
      credentials: 'include',
      headers: JSON_HEADERS,
      body: JSON.stringify({ name, joinAsCaptain }),
    });
    return readJson<LeagueTeamDto>(res);
  },

  async joinTeam(slug: string, joinCode: string): Promise<LeagueTeamDto> {
    const res = await fetch(`/api/leagues/${encodeURIComponent(slug)}/teams/join`, {
      method: 'POST',
      credentials: 'include',
      headers: JSON_HEADERS,
      body: JSON.stringify({ joinCode }),
    });
    return readJson<LeagueTeamDto>(res);
  },

  async addTeamMember(slug: string, teamId: string, userId: string, role: LeagueTeamRole = 1): Promise<LeagueTeamDto[]> {
    const res = await fetch(
      `/api/leagues/${encodeURIComponent(slug)}/teams/${encodeURIComponent(teamId)}/members`,
      {
        method: 'POST',
        credentials: 'include',
        headers: JSON_HEADERS,
        body: JSON.stringify({ userId, role }),
      },
    );
    return readJson<LeagueTeamDto[]>(res);
  },

  async leaveTeam(
    slug: string,
    teamId: string,
    confirmArchive = false,
  ): Promise<{ ok: true; result: LeagueLeaveTeamResultDto } | { ok: false; needsConfirmArchive: boolean; message: string }> {
    const res = await fetch(
      `/api/leagues/${encodeURIComponent(slug)}/teams/${encodeURIComponent(teamId)}/leave`,
      {
        method: 'POST',
        credentials: 'include',
        headers: JSON_HEADERS,
        body: JSON.stringify({ confirmArchive }),
      },
    );
    if (res.ok) {
      return { ok: true, result: (await res.json()) as LeagueLeaveTeamResultDto };
    }
    let errorCode = '';
    let message = `Request failed (${res.status})`;
    try {
      const payload = (await res.json()) as { error?: string; message?: string };
      errorCode = payload.error ?? '';
      message = payload.message ?? message;
    } catch {
      // Keep default message
    }
    return {
      ok: false,
      needsConfirmArchive: res.status === 409 && errorCode === 'archive_confirmation_required',
      message,
    };
  },

  async archiveTeam(slug: string, teamId: string, archived = true): Promise<void> {
    const res = await fetch(
      `/api/leagues/${encodeURIComponent(slug)}/teams/${encodeURIComponent(teamId)}/archive?archived=${archived}`,
      {
        method: 'POST',
        credentials: 'include',
        headers: { 'X-Requested-With': 'XMLHttpRequest' },
      },
    );
    if (!res.ok) {
      await readJson(res);
    }
  },

  async transferCaptain(slug: string, teamId: string, userId: string): Promise<LeagueTeamDto[]> {
    const res = await fetch(
      `/api/leagues/${encodeURIComponent(slug)}/teams/${encodeURIComponent(teamId)}/captain`,
      {
        method: 'POST',
        credentials: 'include',
        headers: JSON_HEADERS,
        body: JSON.stringify({ userId }),
      },
    );
    return readJson<LeagueTeamDto[]>(res);
  },

  async listRecentMatches(slug: string): Promise<LeagueRecentMatchDto[]> {
    const res = await fetch(`/api/leagues/${encodeURIComponent(slug)}/matches`, { credentials: 'include' });
    return readJson<LeagueRecentMatchDto[]>(res);
  },

  async getStandings(slug: string): Promise<LeagueStandingsResponseDto> {
    const res = await fetch(`/api/leagues/${encodeURIComponent(slug)}/standings`, { credentials: 'include' });
    return readJson<LeagueStandingsResponseDto>(res);
  },
};
