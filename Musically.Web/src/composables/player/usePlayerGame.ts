import { computed, onScopeDispose, shallowRef } from 'vue';
import type { RouteLocationNormalizedLoaded, Router } from 'vue-router';
import { useRoundElapsedTimer } from '@/composables/useGameTimers';
import { PENDING_GUEST_CLAIM_KEY } from '@/composables/useGuestClaim';
import { useRoomLiveState } from '@/composables/useRoomLiveState';
import { useScoreboards } from '@/composables/useScoreboards';
import { gameHubClient } from '@/services/gameHubClient';
import {
  DEFAULT_MATCH_EVENT_SETTINGS,
  type MatchEventSettingsDto,
  type PlayerSolveOutcome,
  type PlayerSummaryDto,
  type RaffleDrawPublicDto,
  type RaffleTicketDto,
  RoomStatus,
  type RoomSyncSnapshotDto,
  type RoomTeamDto,
  type SongContextDto,
  type SummaryDetailsDto,
} from '@/types/game';
import { getOrCreatePlayerSessionId, normalizeRoomCode } from '@/utils/sessionStorage';

export const PLAYER_DISPLAY_NAME_KEY = 'musically.playerDisplayName';
const ACTIVE_PLAYER_ROOM_KEY = 'musically.activePlayerRoom';

export interface SavedActiveRoom {
  roomCode: string;
  displayName: string;
}

export function readSavedActiveRoom(): SavedActiveRoom | null {
  try {
    const raw = globalThis.sessionStorage?.getItem(ACTIVE_PLAYER_ROOM_KEY);
    if (!raw) {
      return null;
    }
    const parsed = JSON.parse(raw) as Partial<SavedActiveRoom>;
    if (parsed.roomCode && parsed.displayName) {
      return {
        roomCode: normalizeRoomCode(parsed.roomCode),
        displayName: parsed.displayName,
      };
    }
  } catch {
    // Ignore corrupt sessionStorage entries.
  }
  return null;
}

export function saveActiveRoom(code: string, name: string): void {
  try {
    globalThis.sessionStorage?.setItem(
      ACTIVE_PLAYER_ROOM_KEY,
      JSON.stringify({ roomCode: normalizeRoomCode(code), displayName: name }),
    );
  } catch {
    // Ignore storage quota errors.
  }
}

function clearSavedActiveRoom(): void {
  try {
    globalThis.sessionStorage?.removeItem(ACTIVE_PLAYER_ROOM_KEY);
  } catch {
    // Ignore storage errors.
  }
}

/**
 * Coordinates Player room membership, live SignalR sync, score/placement tracking,
 * and stage state transitions cleanly separated from join form, guess input, and stats claim UI.
 */
export function usePlayerGame(route: RouteLocationNormalizedLoaded, router: Router) {
  const playerSessionId = getOrCreatePlayerSessionId();

  const joining = shallowRef(false);
  const joinError = shallowRef<string | null>(null);
  const kickedMessage = shallowRef<string | null>(null);
  const joinedDisplayName = shallowRef('');

  const hasSolvedTitle = shallowRef(false);
  const hasSolvedArtist = shallowRef(false);
  const hasPassedCurrentSong = shallowRef(false);
  const hasSolvedCurrentSong = computed(() => hasSolvedTitle.value && hasSolvedArtist.value);
  const callerTotalScore = shallowRef(0);
  const callerRoundScore = shallowRef(0);
  const callerSongScore = shallowRef(0);
  const personalOutcome = shallowRef<PlayerSolveOutcome | null>(null);
  const roundsSolvedCount = shallowRef(0);
  const solvedRoundIds = new Set<string>();
  const raffleTickets = shallowRef<RaffleTicketDto[]>([]);
  const activeRaffleDraw = shallowRef<RaffleDrawPublicDto | null>(null);
  const matchSettings = shallowRef<MatchEventSettingsDto>({ ...DEFAULT_MATCH_EVENT_SETTINGS });
  const teams = shallowRef<RoomTeamDto[]>([]);
  const myTeamId = shallowRef<string | null>(null);
  const teamBusy = shallowRef(false);
  const teamError = shallowRef<string | null>(null);
  const raffleToastMessage = shallowRef<string | null>(null);
  const claimingRaffle = shallowRef(false);

  const unsubscribers: Array<() => void> = [];
  const RESUME_DEBOUNCE_MS = 1000;
  let lastResumeCheckAt = 0;
  let resumeResyncInFlight = false;
  let resumeListenersAttached = false;

  async function handleResumeResync(): Promise<void> {
    if (typeof document !== 'undefined' && document.visibilityState === 'hidden') {
      return;
    }
    if (kickedMessage.value || !live.roomCode.value || !joinedDisplayName.value) {
      return;
    }
    const now = Date.now();
    if (resumeResyncInFlight || now - lastResumeCheckAt < RESUME_DEBOUNCE_MS) {
      return;
    }
    lastResumeCheckAt = now;
    resumeResyncInFlight = true;
    try {
      await gameHubClient.player.joinRoomAsPlayer(
        live.roomCode.value,
        playerSessionId,
        joinedDisplayName.value,
      );
      live.reconnecting.value = false;
    } catch {
      // Leave state unchanged; SignalR automatic reconnect or next resume retries.
    } finally {
      resumeResyncInFlight = false;
    }
  }

  function onVisibilityOrPageShow(): void {
    void handleResumeResync();
  }
  const live = useRoomLiveState();
  const { startUiTimer, stopUiTimer } = useRoundElapsedTimer(
    live.status,
    live.elapsedMs,
    live.durationMs,
  );
  const scoreboards = useScoreboards({
    roomCode: live.roomCode,
    status: live.status,
    gameRoundNumber: live.gameRoundNumber,
    roundNumber: live.roundNumber,
    songNumber: live.songNumber,
    topPlayers: live.topPlayers,
    finalStandings: live.finalStandings,
  });

  function findPlayerRank(list: readonly PlayerSummaryDto[]): number | null {
    const teamId = myTeamId.value;
    if (teamId) {
      const teamIdx = list.findIndex((p) => p.isTeam === true && p.playerId === teamId);
      if (teamIdx >= 0) {
        return teamIdx + 1;
      }
    }

    const target = joinedDisplayName.value.trim().toLowerCase();
    if (!target) {
      return null;
    }
    const idx = list.findIndex(
      (p) =>
        p.displayName.trim().toLowerCase() === target ||
        (p.isTeam === true &&
          Array.isArray(p.teamMembers) &&
          p.teamMembers.some((member) => member.displayName.trim().toLowerCase() === target)),
    );
    return idx >= 0 ? idx + 1 : null;
  }

  const primaryPlacementRank = computed(() => findPlayerRank(scoreboards.primaryBoardPlayers.value));
  const secondaryPlacementRank = computed(() =>
    findPlayerRank(scoreboards.secondaryBoardPlayers.value),
  );
  const finalRank = computed(() => {
    const list =
      scoreboards.secondaryBoardPlayers.value.length > 0
        ? scoreboards.secondaryBoardPlayers.value
        : live.topPlayers.value;
    return findPlayerRank(list);
  });

  function applySnapshot(snapshot: RoomSyncSnapshotDto): void {
    live.applyCommonSnapshot(snapshot, scoreboards);
    hasSolvedTitle.value = snapshot.hasSolvedTitle;
    hasSolvedArtist.value = snapshot.hasSolvedArtist;
    callerTotalScore.value = snapshot.callerTotalScore;
    callerRoundScore.value = snapshot.callerRoundScore ?? snapshot.callerTotalScore;
    callerSongScore.value = snapshot.callerSongScore ?? 0;
    activeRaffleDraw.value = snapshot.activeRaffleDraw ?? null;
    matchSettings.value = snapshot.matchSettings ?? { ...DEFAULT_MATCH_EVENT_SETTINGS };
    teams.value = snapshot.teams ? [...snapshot.teams] : [];
    myTeamId.value = snapshot.callerTeamId ?? null;
    if (snapshot.callerRaffleTickets) {
      raffleTickets.value = snapshot.callerRaffleTickets;
    }

    if ((hasSolvedTitle.value || hasSolvedArtist.value) && snapshot.currentRoundId) {
      solvedRoundIds.add(snapshot.currentRoundId);
      roundsSolvedCount.value = solvedRoundIds.size;
    }

    if (snapshot.status === RoomStatus.Playing) {
      startUiTimer();
    } else {
      stopUiTimer();
    }

    if (
      snapshot.status === RoomStatus.SongSummary ||
      snapshot.status === RoomStatus.RoundSummary ||
      snapshot.status === RoomStatus.Finished
    ) {
      void scoreboards.fetchFullScoreboards();
    }
  }

  async function joinRoom(code: string, name: string): Promise<void> {
    const normalizedCode = normalizeRoomCode(code);
    const trimmedName = name.trim();
    if (!normalizedCode) {
      joinError.value = 'Enter a room code.';
      return;
    }
    if (!trimmedName) {
      joinError.value = 'Enter a display name.';
      return;
    }

    joining.value = true;
    joinError.value = null;
    kickedMessage.value = null;

    try {
      await gameHubClient.player.joinRoomAsPlayer(normalizedCode, playerSessionId, trimmedName);
      joinedDisplayName.value = trimmedName;
      globalThis.localStorage?.setItem(PLAYER_DISPLAY_NAME_KEY, trimmedName);
      live.roomCode.value = normalizedCode;
      saveActiveRoom(normalizedCode, trimmedName);
      if (route.params.roomCode !== normalizedCode) {
        await router.replace({ name: 'play', params: { roomCode: normalizedCode } });
      }
    } catch (err) {
      clearSavedActiveRoom();
      live.roomCode.value = null;
      joinError.value = err instanceof Error ? err.message : 'Could not join room.';
    } finally {
      joining.value = false;
    }
  }

  function registerHubListeners(): void {
    unsubscribers.push(
      gameHubClient.setHandlers({
        FullStateSync: applySnapshot,
        RoundStarted: (
          roundId,
          roundNum,
          total,
          initialTitleMask,
          initialArtistMask,
          roundDurationMs,
        ) => {
          live.applyRoundStarted(
            roundId,
            roundNum,
            total,
            initialTitleMask,
            initialArtistMask,
            roundDurationMs,
            scoreboards,
          );
          hasSolvedTitle.value = false;
          hasSolvedArtist.value = false;
          hasPassedCurrentSong.value = false;
          personalOutcome.value = null;
          callerSongScore.value = 0;
          startUiTimer();
        },
        SongContextUpdated: (context: SongContextDto) => {
          live.applySongContextUpdated(context);
          if (context.songNumber === 1) {
            callerRoundScore.value = callerSongScore.value;
          }
        },
        RevealCharacters: live.applyRevealCharacters,
        RoundThemeUpdated: live.applyRoundThemeUpdated,
        MatchSettingsUpdated: (settings) => {
          matchSettings.value = settings;
        },
        RoomTeamsUpdated: (nextTeams) => {
          teams.value = [...nextTeams];
        },
        RaffleTicketsAwarded: (award) => {
          const existing = new Map(raffleTickets.value.map((t) => [t.ticketNumber, t]));
          for (const ticket of award.tickets) {
            existing.set(ticket.ticketNumber, ticket);
          }
          raffleTickets.value = [...existing.values()].sort(
            (a, b) => b.ticketNumber - a.ticketNumber,
          );
          raffleToastMessage.value = award.summaryMessage;
        },
        RaffleDrawUpdated: (draw) => {
          activeRaffleDraw.value = draw;
          if (draw?.winningTicketNumber) {
            raffleTickets.value = raffleTickets.value.map((t) =>
              t.ticketNumber === draw.winningTicketNumber
                ? {
                    ...t,
                    status:
                      draw.status === 3
                        ? 2
                        : draw.status === 4
                          ? 3
                          : draw.status === 5
                            ? 4
                            : 1,
                  }
                : t,
            );
          }
        },
        RoundPaused: (roundId, pausedElapsedMs) => {
          if (live.applyRoundPaused(roundId, pausedElapsedMs)) {
            stopUiTimer();
          }
        },
        RoundResumed: (roundId, resumedElapsedMs) => {
          if (live.applyRoundResumed(roundId, resumedElapsedMs)) {
            startUiTimer();
          }
        },
        GuessAccepted: (roundId, target, pointsAwarded, totalScore, rankInRound, fullySolved) => {
          if (live.currentRoundId.value && roundId !== live.currentRoundId.value) {
            return;
          }
          const normalizedTarget = target.toLowerCase();
          if (normalizedTarget === 'artist') {
            hasSolvedArtist.value = true;
          } else {
            hasSolvedTitle.value = true;
          }

          const prev = personalOutcome.value?.roundId === roundId ? personalOutcome.value : null;
          const titleSolve =
            normalizedTarget === 'title' ? { pointsAwarded, rankInRound } : (prev?.titleSolve ?? null);
          const artistSolve =
            normalizedTarget === 'artist' ? { pointsAwarded, rankInRound } : (prev?.artistSolve ?? null);

          callerTotalScore.value = totalScore;
          callerSongScore.value += pointsAwarded;
          callerRoundScore.value += pointsAwarded;
          personalOutcome.value = {
            roundId,
            titleSolve,
            artistSolve,
            pointsAwarded: (prev?.pointsAwarded ?? 0) + pointsAwarded,
            totalScore,
            rankInRound,
            fullySolved,
          };
          solvedRoundIds.add(roundId);
          roundsSolvedCount.value = solvedRoundIds.size;
        },
        StageSummaryUpdated: (summary: SummaryDetailsDto) => {
          stopUiTimer();
          live.applyStageSummaryUpdated(summary, scoreboards);
          void scoreboards.fetchFullScoreboards();
        },
        StandingsUpdated: (summary, updatedTopPlayers) => {
          live.topPlayers.value = updatedTopPlayers;
          const selfMatch = updatedTopPlayers.find(
            (p) =>
              p.displayName.trim().toLowerCase() === joinedDisplayName.value.trim().toLowerCase(),
          );
          if (selfMatch) {
            callerTotalScore.value = selfMatch.totalScore;
          }
          if (summary) {
            scoreboards.applySummaryDetails(summary);
            if (summary.status === RoomStatus.Finished) {
              live.finalStandings.value = summary.secondaryTop;
            }
          }
          if (live.isSummaryStage.value || live.status.value === RoomStatus.Finished) {
            void scoreboards.fetchFullScoreboards();
          }
        },
        RoomOptionsUpdated: (options) => {
          live.applyRoomOptions(options);
        },
        KickedFromRoom: (_kickedRoomCode, reason) => {
          stopUiTimer();
          clearSavedActiveRoom();
          live.resetLiveState();
          scoreboards.clearScoreboards();
          personalOutcome.value = null;
          kickedMessage.value = reason || 'Removed from room';
          joinError.value = reason || 'Removed from room';
        },
        GameEnded: (totalRoundsCount, finalLeaderboard) => {
          stopUiTimer();
          live.applyGameEnded(totalRoundsCount, finalLeaderboard);
          void scoreboards.fetchFullScoreboards();
        },
      }),
    );

    unsubscribers.push(
      gameHubClient.onReconnecting(() => {
        live.reconnecting.value = true;
      }),
      gameHubClient.onClose(() => {
        live.reconnecting.value = false;
      }),
      gameHubClient.onReconnected(async () => {
        live.reconnecting.value = false;
        if (kickedMessage.value || !live.roomCode.value || !joinedDisplayName.value) {
          return;
        }
        try {
          await gameHubClient.player.joinRoomAsPlayer(
            live.roomCode.value,
            playerSessionId,
            joinedDisplayName.value,
          );
        } catch (err) {
          joinError.value =
            err instanceof Error ? err.message : 'Failed to resync room after reconnect.';
        }
      }),
    );

    if (!resumeListenersAttached && typeof document !== 'undefined' && typeof window !== 'undefined') {
      document.addEventListener('visibilitychange', onVisibilityOrPageShow);
      window.addEventListener('pageshow', onVisibilityOrPageShow);
      resumeListenersAttached = true;
    }
  }

  function handleLeaveRoom(): void {
    stopUiTimer();
    clearSavedActiveRoom();
    live.resetLiveState();
    scoreboards.clearScoreboards();
    personalOutcome.value = null;
    hasSolvedTitle.value = false;
    hasSolvedArtist.value = false;
    callerTotalScore.value = 0;
    callerRoundScore.value = 0;
    callerSongScore.value = 0;
    roundsSolvedCount.value = 0;
    solvedRoundIds.clear();
    void router.replace({ name: 'play' });
  }

  function handleAdoptedDisplayName(displayName: string): void {
    joinedDisplayName.value = displayName;
    globalThis.localStorage?.setItem(PLAYER_DISPLAY_NAME_KEY, displayName);
    if (live.roomCode.value) {
      saveActiveRoom(live.roomCode.value, displayName);
    }
  }

  async function passCurrentSong(): Promise<void> {
    if (!live.roomCode.value || !live.currentRoundId.value || hasPassedCurrentSong.value) {
      return;
    }
    const accepted = await gameHubClient.player.passCurrentSong(
      live.roomCode.value,
      playerSessionId,
      live.currentRoundId.value,
    );
    if (accepted) {
      hasPassedCurrentSong.value = true;
    }
  }

  function clearPendingClaimFlag(): void {
    globalThis.sessionStorage?.removeItem(PENDING_GUEST_CLAIM_KEY);
  }

  onScopeDispose(() => {
    stopUiTimer();
    if (resumeListenersAttached && typeof document !== 'undefined' && typeof window !== 'undefined') {
      document.removeEventListener('visibilitychange', onVisibilityOrPageShow);
      window.removeEventListener('pageshow', onVisibilityOrPageShow);
      resumeListenersAttached = false;
    }
    for (const unsubscribe of unsubscribers) {
      unsubscribe();
    }
    unsubscribers.length = 0;
  });

  return {
    playerSessionId,
    joining,
    joinError,
    kickedMessage,
    joinedRoomCode: live.roomCode,
    joinedDisplayName,
    status: live.status,
    roundNumber: live.roundNumber,
    totalRounds: live.totalRounds,
    gameRoundNumber: live.gameRoundNumber,
    songsPerRound: live.songsPerRound,
    songNumber: live.songNumber,
    effectiveSongsInRound: live.effectiveSongsInRound,
    roundPlaylistName: live.roundPlaylistName,
    currentRoundId: live.currentRoundId,
    currentTitleMask: live.currentTitleMask,
    currentArtistMask: live.currentArtistMask,
    durationMs: live.durationMs,
    hasSolvedTitle,
    hasSolvedArtist,
    hasPassedCurrentSong,
    hasSolvedCurrentSong,
    allowPlayerPass: live.allowPlayerPass,
    hideLiveScoresUntilSummary: live.hideLiveScoresUntilSummary,
    roomOptions: live.roomOptions,
    callerTotalScore,
    callerRoundScore,
    personalOutcome,
    roundsSolvedCount,
    raffleTickets,
    activeRaffleDraw,
    raffleToastMessage,
    claimingRaffle,
    claimRaffleTicket: async (ticketNumber: number) => {
      if (!live.roomCode.value) return;
      claimingRaffle.value = true;
      try {
        activeRaffleDraw.value = await gameHubClient.player.claimRaffleTicket(
          live.roomCode.value,
          playerSessionId,
          ticketNumber,
        );
      } finally {
        claimingRaffle.value = false;
      }
    },
    dismissRaffleToast: () => {
      raffleToastMessage.value = null;
    },
    matchSettings,
    teams,
    myTeamId,
    roundTheme: live.roundTheme,
    submitThemeGuess: async (guessText: string) => {
      if (!live.roomCode.value) return;
      await gameHubClient.player.submitThemeGuess(
        live.roomCode.value,
        playerSessionId,
        guessText,
      );
      if (live.roundTheme.value) {
        live.applyRoundThemeUpdated({
          ...live.roundTheme.value,
          hasCallerGuessedCurrentSong: true,
        });
      }
    },
    teamBusy,
    teamError,
    createTeam: async (teamName: string) => {
      if (!live.roomCode.value) return;
      teamBusy.value = true;
      teamError.value = null;
      try {
        const created = await gameHubClient.player.createTeam(
          live.roomCode.value,
          playerSessionId,
          teamName,
        );
        myTeamId.value = created.teamId;
      } catch (err) {
        teamError.value = err instanceof Error ? err.message : 'Unable to create team.';
      } finally {
        teamBusy.value = false;
      }
    },
    joinTeam: async (teamCode: string) => {
      if (!live.roomCode.value) return;
      teamBusy.value = true;
      teamError.value = null;
      try {
        const joined = await gameHubClient.player.joinTeam(
          live.roomCode.value,
          playerSessionId,
          teamCode,
        );
        myTeamId.value = joined.teamId;
      } catch (err) {
        teamError.value = err instanceof Error ? err.message : 'Unable to join team.';
      } finally {
        teamBusy.value = false;
      }
    },
    renameTeam: async (newTeamName: string) => {
      if (!live.roomCode.value) return;
      teamBusy.value = true;
      teamError.value = null;
      try {
        const renamed = await gameHubClient.player.renameTeam(
          live.roomCode.value,
          playerSessionId,
          newTeamName,
        );
        myTeamId.value = renamed.teamId;
      } catch (err) {
        teamError.value = err instanceof Error ? err.message : 'Unable to rename team.';
      } finally {
        teamBusy.value = false;
      }
    },
    leaveTeam: async () => {
      if (!live.roomCode.value) return;
      teamBusy.value = true;
      teamError.value = null;
      try {
        await gameHubClient.player.leaveTeam(live.roomCode.value, playerSessionId);
        myTeamId.value = null;
      } catch (err) {
        teamError.value = err instanceof Error ? err.message : 'Unable to leave team.';
      } finally {
        teamBusy.value = false;
      }
    },
    topPlayers: live.topPlayers,
    reconnecting: live.reconnecting,
    timeRemainingMs: live.timeRemainingMs,
    progressPercent: live.progressPercent,
    primaryPlacementRank,
    secondaryPlacementRank,
    finalRank,
    ...scoreboards,
    registerHubListeners,
    joinRoom,
    handleLeaveRoom,
    handleAdoptedDisplayName,
    passCurrentSong,
    clearPendingClaimFlag,
  };
}
