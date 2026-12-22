import { describe, expect, it } from 'vitest';
import { createSSRApp, h } from 'vue';
import { renderToString } from 'vue/server-renderer';
import HostThemeGuessesPanel from '@/components/host/live/HostThemeGuessesPanel.vue';
import RoundThemeGearDropdown from '@/components/host/queue/RoundThemeGearDropdown.vue';
import HostThemeRulesSection from '@/components/host/rules/HostThemeRulesSection.vue';
import PlayerThemeGuessCard from '@/components/player/PlayerThemeGuessCard.vue';
import {
  DEFAULT_THEME_RULES,
  ThemeRevealTiming,
  ThemeRewardType,
  type RoundThemeStateDto,
  type ThemeGuessDto,
} from '@/types/game';

const BASE_THEME_STATE: RoundThemeStateDto = {
  gameRoundNumber: 1,
  isThemeRound: true,
  guessesOpen: true,
  hasAnyWinner: false,
  revealedThemeAnswer: null,
  effectiveRevealTiming: ThemeRevealTiming.EndOfRound,
  effectiveRewardType: ThemeRewardType.BonusPoints,
  effectiveBonusPoints: 500,
  effectiveRaffleTickets: 1,
  winnerPlayerIds: [],
  winnerTeamIds: [],
  canUndoWinners: true,
  hasCallerGuessedCurrentSong: false,
};

describe('Guess the Theme & Playlist Privacy (#69)', () => {
  it('renders HostThemeRulesSection and disables Raffle Tickets when raffles are off', async () => {
    const html = await renderToString(
      createSSRApp({
        render: () =>
          h(HostThemeRulesSection, {
            modelValue: { ...DEFAULT_THEME_RULES },
            rafflesEnabled: false,
          }),
      }),
    );
    expect(html).toContain('Theme Rounds &amp; Playlist Privacy');
    expect(html).toContain('Hide Playlist Names from Players &amp; Stage');
    expect(html).toContain('Close Guesses When Solved');
    expect(html).toContain('Raffle Tickets (Raffles Off)');

    const ticketsOnSolveHtml = await renderToString(
      createSSRApp({
        render: () =>
          h(HostThemeRulesSection, {
            modelValue: {
              ...DEFAULT_THEME_RULES,
              defaultRewardType: ThemeRewardType.RaffleTickets,
              revealTiming: ThemeRevealTiming.OnSolve,
            },
            rafflesEnabled: true,
          }),
      }),
    );
    expect(ticketsOnSolveHtml).toContain('Default Raffle Tickets');
    expect(ticketsOnSolveHtml).not.toContain('Default Bonus Points');
    expect(ticketsOnSolveHtml).not.toContain('Close Guesses When Solved');
  });

  it('renders RoundThemeGearDropdown trigger badge when round is marked Theme Round', async () => {
    const html = await renderToString(
      createSSRApp({
        render: () =>
          h(RoundThemeGearDropdown, {
            gameRoundNumber: 2,
            playlistName: '90s Hits',
            isThemeRound: true,
            rafflesEnabled: true,
          }),
      }),
    );
    expect(html).toContain('round-theme-gear-2');
    expect(html).toContain('Theme: 90s Hits');
  });

  it('renders HostThemeGuessesPanel in FIFO order with multi-winner Pick Winner and Undo buttons', async () => {
    const guesses: ThemeGuessDto[] = [
      {
        guessId: 'g-2',
        gameRoundNumber: 1,
        songNumber: 1,
        playerId: 'p-2',
        displayName: 'Bob',
        teamId: 't-1',
        teamName: 'Rockers',
        guessText: 'Film Scores',
        submittedAtUtc: '2026-12-21T18:00:05Z',
        isWinner: false,
        bonusPointsAwarded: 0,
        raffleTicketsAwarded: 0,
      },
      {
        guessId: 'g-1',
        gameRoundNumber: 1,
        songNumber: 1,
        playerId: 'p-1',
        displayName: 'Alice',
        teamId: null,
        teamName: null,
        guessText: 'Movies',
        submittedAtUtc: '2026-12-21T18:00:01Z',
        isWinner: true,
        bonusPointsAwarded: 500,
        raffleTicketsAwarded: 0,
      },
    ];

    const html = await renderToString(
      createSSRApp({
        render: () =>
          h(HostThemeGuessesPanel, {
            guesses,
            themeState: { ...BASE_THEME_STATE, hasAnyWinner: true, canUndoWinners: true },
          }),
      }),
    );

    expect(html).toContain('Round Theme Guesses');
    expect(html.indexOf('Alice')).toBeLessThan(html.indexOf('Bob'));
    expect(html).toContain('Rockers');
    expect(html).toContain('Undo');
    expect(html).toContain('Pick Winner');
    expect(html).toContain('dismiss-theme-guess-1');
  });

  it('renders PlayerThemeGuessCard open input, closed solved state, and revealed answer', async () => {
    const openHtml = await renderToString(
      createSSRApp({
        render: () => h(PlayerThemeGuessCard, { themeState: BASE_THEME_STATE }),
      }),
    );
    expect(openHtml).toContain('Guess Round Theme...');

    const closedHtml = await renderToString(
      createSSRApp({
        render: () =>
          h(PlayerThemeGuessCard, {
            themeState: { ...BASE_THEME_STATE, guessesOpen: false, hasAnyWinner: true },
          }),
      }),
    );
    expect(closedHtml).toContain('Theme Solved! Waiting for reveal.');

    const revealedHtml = await renderToString(
      createSSRApp({
        render: () =>
          h(PlayerThemeGuessCard, {
            themeState: {
              ...BASE_THEME_STATE,
              guessesOpen: false,
              hasAnyWinner: true,
              revealedThemeAnswer: 'Movie Soundtracks',
            },
          }),
      }),
    );
    expect(revealedHtml).toContain('Movie Soundtracks');
  });
});
