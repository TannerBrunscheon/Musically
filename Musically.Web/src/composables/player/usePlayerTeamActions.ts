import { shallowRef, type ShallowRef } from 'vue';
import { gameHubClient } from '@/services/gameHubClient';

export interface PlayerTeamActionsOptions {
  roomCode: ShallowRef<string | null>;
  myTeamId: ShallowRef<string | null>;
  playerSessionId: string;
}

/**
 * Encapsulates player lobby team creation, joining, renaming, and leaving mutations
 * with shared busy/error state.
 */
export function usePlayerTeamActions(options: PlayerTeamActionsOptions) {
  const teamBusy = shallowRef(false);
  const teamError = shallowRef<string | null>(null);

  async function runTeamAction(fallbackError: string, action: (code: string) => Promise<void>): Promise<void> {
    const code = options.roomCode.value;
    if (!code) {
      return;
    }
    teamBusy.value = true;
    teamError.value = null;
    try {
      await action(code);
    } catch (err) {
      teamError.value = err instanceof Error ? err.message : fallbackError;
    } finally {
      teamBusy.value = false;
    }
  }

  return {
    teamBusy,
    teamError,
    createTeam: (teamName: string) =>
      runTeamAction('Unable to create team.', async (code) => {
        const created = await gameHubClient.player.createTeam(
          code,
          options.playerSessionId,
          teamName,
        );
        options.myTeamId.value = created.teamId;
      }),
    joinTeam: (teamCode: string) =>
      runTeamAction('Unable to join team.', async (code) => {
        const joined = await gameHubClient.player.joinTeam(
          code,
          options.playerSessionId,
          teamCode,
        );
        options.myTeamId.value = joined.teamId;
      }),
    renameTeam: (newTeamName: string) =>
      runTeamAction('Unable to rename team.', async (code) => {
        const renamed = await gameHubClient.player.renameTeam(
          code,
          options.playerSessionId,
          newTeamName,
        );
        options.myTeamId.value = renamed.teamId;
      }),
    leaveTeam: () =>
      runTeamAction('Unable to leave team.', async (code) => {
        await gameHubClient.player.leaveTeam(code, options.playerSessionId);
        options.myTeamId.value = null;
      }),
  };
}
