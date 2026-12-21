import { describe, expect, it } from 'vitest';
import { createSSRApp, h } from 'vue';
import { renderToString } from 'vue/server-renderer';
import HostRaffleRulesSection from '@/components/host/rules/HostRaffleRulesSection.vue';
import PlayerRaffleDrawer from '@/components/player/PlayerRaffleDrawer.vue';
import StageRaffleDrawOverlay from '@/components/stage/StageRaffleDrawOverlay.vue';
import {
  GameRulesPreset,
  RaffleDrawStatus,
  RaffleTicketStatus,
} from '@/types/game';
import {
  createDefaultRaffleOptions,
  GAME_RULES_PRESETS,
} from '@/utils/gameRulePresets';

async function render(component: unknown, props: Record<string, unknown>): Promise<string> {
  return renderToString(createSSRApp({ render: () => h(component as never, props) }));
}

describe('#55 Drink Raffles UI & Presets', () => {
  it('enables raffles by default on all presets except Hardcore Purist', () => {
    for (const def of GAME_RULES_PRESETS) {
      if (def.preset === GameRulesPreset.HardcorePurist) {
        expect(def.options.raffles?.enabled).toBe(false);
      } else {
        expect(def.options.raffles?.enabled).toBe(true);
      }
    }
  });

  it('renders HostRaffleRulesSection with default rules and Add Score Suffix button', async () => {
    const html = await render(HostRaffleRulesSection, {
      modelValue: createDefaultRaffleOptions(true),
      disabled: false,
    });

    expect(html).toContain('host-raffle-rules-section');
    expect(html).toContain('Song Participation');
    expect(html).toContain('Song Winner');
    expect(html).toContain('Score Ends In');
    expect(html).toContain('Score Includes');
    expect(html).toContain('add-raffle-rule-btn');
  });

  it('renders StageRaffleDrawOverlay spinning without revealing winner name', async () => {
    const html = await render(StageRaffleDrawOverlay, {
      draw: {
        drawId: 'd-1',
        status: RaffleDrawStatus.Spinning,
        eligibleTicketCount: 12,
        eligiblePlayerCount: 5,
        spinDurationMs: 3500,
        spinSeed: 99,
      },
    });

    expect(html).toContain('stage-raffle-draw-overlay');
    expect(html).toContain('Drawing Winner');
    expect(html).not.toContain('Claimed');
  });

  it('renders PlayerRaffleDrawer claim button and switches to bartender pass once claimed', async () => {
    const baseTicket = {
      ticketNumber: 14,
      playerId: 'p-1',
      displayName: 'Alice',
      ruleKey: 'song_winner',
      reasonLabel: 'R1 S1 Winner',
      gameRoundNumber: 1,
      songNumber: 1,
      status: RaffleTicketStatus.WonPendingClaim,
    };

    const pendingHtml = await render(PlayerRaffleDrawer, {
      tickets: [baseTicket],
      activeDraw: {
        drawId: 'd-1',
        status: RaffleDrawStatus.PendingClaim,
        eligibleTicketCount: 10,
        eligiblePlayerCount: 5,
        spinDurationMs: 3500,
        spinSeed: 42,
        winningTicketNumber: 14,
        winnerPlayerId: 'p-1',
        winnerDisplayName: 'Alice',
        winnerReasonLabel: 'R1 S1 Winner',
      },
      toastMessage: '+1 Raffle Ticket!',
    });

    expect(pendingHtml).toContain('player-raffle-toast');
    expect(pendingHtml).toContain('Tap to Claim Drink (#014)');

    const claimedHtml = await render(PlayerRaffleDrawer, {
      tickets: [{ ...baseTicket, status: RaffleTicketStatus.Claimed }],
      activeDraw: {
        drawId: 'd-1',
        status: RaffleDrawStatus.Claimed,
        eligibleTicketCount: 10,
        eligiblePlayerCount: 5,
        spinDurationMs: 3500,
        spinSeed: 42,
        winningTicketNumber: 14,
        winnerPlayerId: 'p-1',
        winnerDisplayName: 'Alice',
        winnerReasonLabel: 'R1 S1 Winner',
      },
    });

    expect(claimedHtml).toContain('Claimed');
    expect(claimedHtml).toContain('Show Host / Bartender');
    expect(claimedHtml).toContain('#014');
  });
});
