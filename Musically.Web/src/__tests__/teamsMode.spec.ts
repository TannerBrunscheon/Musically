import { describe, expect, it } from 'vitest';
import { createSSRApp, h } from 'vue';
import { renderToString } from 'vue/server-renderer';
import ChunkedLeaderboardReveal from '@/components/ChunkedLeaderboardReveal.vue';
import HostModerationPanel from '@/components/host/live/HostModerationPanel.vue';
import HostSettingsPanel from '@/components/host/rules/HostSettingsPanel.vue';
import MatchEventSettingsSection from '@/components/host/setup/MatchEventSettingsSection.vue';
import LeaderboardPanel from '@/components/LeaderboardPanel.vue';
import PlayerTeamLobbyCard from '@/components/player/PlayerTeamLobbyCard.vue';
import {
  CompetitionFormat,
  DEFAULT_MATCH_EVENT_SETTINGS,
  type PlayerSummaryDto,
  RoomStatus,
  ScoringMode,
} from '@/types/game';

const TEAM_ROW: PlayerSummaryDto = {
  playerId: 'team-1',
  displayName: 'Table Rocket',
  totalScore: 1700,
  lastSongPoints: 800,
  isRegistered: false,
  isTeam: true,
  teamCode: 'ABCD',
  teamMembers: [
    { playerId: 'p-1', displayName: 'Alice', totalScore: 900, lastSongPoints: 300, isRegistered: true },
    { playerId: 'p-2', displayName: 'Bob', totalScore: 800, lastSongPoints: 800, isRegistered: false },
  ],
};

const SOLO_ROW: PlayerSummaryDto = {
  playerId: 'p-3',
  displayName: 'SoloSam',
  totalScore: 850,
  lastSongPoints: 400,
  isRegistered: false,
};

describe('Teams Mode UI (#56)', () => {
  it('moves Show Team Members on Stage to Show Controls (Teams Mode only) and removes MatchEventSettingsSection', async () => {
    const teamsHtml = await renderToString(
      createSSRApp({
        render: () =>
          h(HostSettingsPanel, {
            status: RoomStatus.Playing,
            matchSettings: {
              ...DEFAULT_MATCH_EVENT_SETTINGS,
              competitionFormat: CompetitionFormat.Teams,
              eventTitle: 'Taproom Tuesday',
              showTeamMembersOnStage: true,
            },
          }),
      }),
    );

    expect(teamsHtml).toContain('Show Controls');
    expect(teamsHtml).not.toContain('settings-match-event-slot');
    expect(teamsHtml).not.toContain('Match / Event Settings');
    expect(teamsHtml).toContain('show-controls-team-members');
    expect(teamsHtml).toMatch(/id="showControlsTeamMembers"[^>]*>/);
    const showMembersTag = teamsHtml.match(/<input[^>]*id="showControlsTeamMembers"[^>]*>/)?.[0] ?? '';
    expect(showMembersTag).not.toContain('disabled');

    const soloHtml = await renderToString(
      createSSRApp({
        render: () =>
          h(HostSettingsPanel, {
            status: RoomStatus.Playing,
            matchSettings: {
              ...DEFAULT_MATCH_EVENT_SETTINGS,
              competitionFormat: CompetitionFormat.Solo,
            },
          }),
      }),
    );
    expect(soloHtml).not.toContain('show-controls-team-members');
    expect(soloHtml).not.toContain('id="showControlsTeamMembers"');
  });

  it('shows team-specific setup controls in MatchEventSettingsSection without live Show Team Members toggle', async () => {
    const app = createSSRApp({
      render: () =>
        h(MatchEventSettingsSection, {
          modelValue: {
            ...DEFAULT_MATCH_EVENT_SETTINGS,
            competitionFormat: CompetitionFormat.Teams,
            maxTeamSize: 6,
          },
        }),
    });

    const html = await renderToString(app);
    expect(html).toContain('Max Team Size');
    expect(html).toContain('Allow Team Creation in Lobby');
    expect(html).toContain('Require Registered Account');
    expect(html).not.toContain('Show Team Members on Stage');
    expect(html).not.toContain('Require Team Code to Join');
  });

  it('renders nested team members in LeaderboardPanel and ChunkedLeaderboardReveal 2-1-3 podium', async () => {
    const lbHtml = await renderToString(
      createSSRApp({
        render: () =>
          h(LeaderboardPanel, {
            players: [TEAM_ROW, SOLO_ROW],
            showPodium: true,
            showLastSongPoints: true,
            highlightDisplayName: 'Alice',
          }),
      }),
    );
    expect(lbHtml).toContain('Table Rocket');
    expect(lbHtml).toContain('ms-leaderboard-row--highlight');
    expect(lbHtml).toContain('podium-team-members');
    expect(lbHtml).toContain('leaderboard-team-members');
    expect(lbHtml).toContain('Alice');
    expect(lbHtml).toContain('Bob');
    expect(lbHtml).toContain('SoloSam');

    const podiumHtml = await renderToString(
      createSSRApp({
        render: () =>
          h(ChunkedLeaderboardReveal, {
            players: [TEAM_ROW, SOLO_ROW],
            showPodium: true,
            immediate: true,
          }),
      }),
    );
    expect(podiumHtml).toContain('podium-213');
    expect(podiumHtml).toContain('podium-team-members');
    expect(podiumHtml).toContain('Alice');
    expect(podiumHtml).toContain('Bob');
  });

  it('renders PlayerTeamLobbyCard with team code and leave button when joined', async () => {
    const html = await renderToString(
      createSSRApp({
        render: () =>
          h(PlayerTeamLobbyCard, {
            matchSettings: { ...DEFAULT_MATCH_EVENT_SETTINGS, competitionFormat: CompetitionFormat.Teams },
            teams: [
              {
                teamId: 'team-1',
                name: 'Table Rocket',
                teamCode: 'ABCD',
                memberCount: 2,
                memberPlayerIds: ['p-1', 'p-2'],
              },
            ],
            myTeamId: 'team-1',
            isLobby: true,
          }),
      }),
    );
    expect(html).toContain('Table Rocket');
    expect(html).toContain('ABCD');
    expect(html).toContain('Leave Team');
  });

  it('accepts teamsMode prop on HostModerationPanel cleanly', async () => {
    const html = await renderToString(
      createSSRApp({
        render: () =>
          h(HostModerationPanel, {
            teamsMode: true,
            status: RoomStatus.Playing,
            roster: {
              roomCode: 'TEAM01',
              currentGameRoundNumber: 1,
              scoringMode: ScoringMode.Absolute,
              totalCount: 1,
              page: 1,
              pageSize: 20,
              totalPages: 1,
              players: [
                {
                  playerId: 'p-1',
                  displayName: 'Alice',
                  isRegistered: true,
                  isConnected: true,
                  currentSongScore: 900,
                  currentRoundScore: 900,
                  totalScore: 900,
                  hasSolvedTitle: true,
                  hasSolvedArtist: true,
                  roundScores: { '1': 900 },
                },
              ],
            },
          }),
      }),
    );
    expect(html).toContain('Alice');
  });
});
