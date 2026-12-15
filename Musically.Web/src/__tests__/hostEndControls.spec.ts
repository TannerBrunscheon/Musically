import { createPinia, setActivePinia } from 'pinia';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { shallowRef } from 'vue';
import { MemoryStorage } from '@/__tests__/helpers/memoryStorage';
import { renderViewWithExposed } from '@/__tests__/helpers/ssrRenderHelpers';
import { useHostTransport } from '@/composables/host/useHostTransport';
import { gameHubClient } from '@/services/gameHubClient';
import { RoomStatus } from '@/types/game';
import HostView from '@/views/HostView.vue';

describe('HostView Close Room & End Game controls', () => {
  beforeEach(() => {
    setActivePinia(createPinia());
    vi.stubGlobal('localStorage', new MemoryStorage());
    vi.stubGlobal('sessionStorage', new MemoryStorage());
  });

  afterEach(() => {
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
  });

  it('renders Close Room in Lobby and End Game in Buffering/Playing/Paused, hidden in Finished', async () => {
    const lobby = await renderViewWithExposed<{ roomCode: { value: string | null }; status: { value: number } }>(
      HostView,
      '/host',
      (inst) => {
        inst.roomCode.value = 'END1';
        inst.status.value = RoomStatus.Lobby;
      },
      { authenticateHost: true },
    );
    expect(lobby.html).toContain('Close Room');
    expect(lobby.html).not.toContain('>End Game<');

    const buffering = await renderViewWithExposed<{ roomCode: { value: string | null }; status: { value: number } }>(
      HostView,
      '/host',
      (inst) => {
        inst.roomCode.value = 'END2';
        inst.status.value = RoomStatus.Buffering;
      },
      { authenticateHost: true },
    );
    expect(buffering.html).toContain('End Game');

    const paused = await renderViewWithExposed<{ roomCode: { value: string | null }; status: { value: number } }>(
      HostView,
      '/host',
      (inst) => {
        inst.roomCode.value = 'END3';
        inst.status.value = RoomStatus.Paused;
      },
      { authenticateHost: true },
    );
    expect(paused.html).toContain('End Game');

    const playingConfirm = await renderViewWithExposed<{
      roomCode: { value: string | null };
      status: { value: number };
      confirmingEndGame: { value: boolean };
      handleHeaderEndClick: () => void;
    }>(
      HostView,
      '/host',
      (inst) => {
        inst.roomCode.value = 'END3B';
        inst.status.value = RoomStatus.Playing;
        inst.confirmingEndGame.value = true;
      },
      { authenticateHost: true },
    );
    expect(playingConfirm.html).toContain('role="alertdialog"');
    expect(playingConfirm.html).toContain('End this game early?');
    expect(playingConfirm.html).toContain('Confirm End Game');
    expect(playingConfirm.html).toContain('Keep Playing');

    // Mid-game header click requires confirmation before triggering FinishGame.
    const finishSpy = vi.spyOn(gameHubClient.host, 'finishGame').mockResolvedValue(undefined);
    playingConfirm.exposed.confirmingEndGame.value = false;
    playingConfirm.exposed.handleHeaderEndClick();
    expect(playingConfirm.exposed.confirmingEndGame.value).toBe(true);
    expect(finishSpy).not.toHaveBeenCalled();

    const finished = await renderViewWithExposed<{ roomCode: { value: string | null }; status: { value: number } }>(
      HostView,
      '/host',
      (inst) => {
        inst.roomCode.value = 'END4';
        inst.status.value = RoomStatus.Finished;
      },
      { authenticateHost: true },
    );
    expect(finished.html).not.toContain('Close Room');
    expect(finished.html).not.toContain('End Game');
  });

  it('allows handleFinishGame from non-summary phases (Lobby, Buffering, Playing, Paused)', async () => {
    const finishSpy = vi.spyOn(gameHubClient.host, 'finishGame').mockResolvedValue(undefined);
    const fadeSpy = vi.fn().mockResolvedValue(undefined);
    const setBusyAction = vi.fn();
    const setErrorMessage = vi.fn();
    const transport = useHostTransport({
      hub: gameHubClient,
      roomCode: shallowRef('END5'),
      status: shallowRef(RoomStatus.Buffering),
      currentRoundId: shallowRef(null),
      isSummaryStage: shallowRef(false),
      requireHostToken: () => 'host-tok',
      setBusyAction,
      setErrorMessage,
      setAudioErrorMessage: vi.fn(),
      unlockFromGesture: vi.fn().mockResolvedValue(undefined),
      resumePlayback: vi.fn().mockResolvedValue(undefined),
      syncFromPauseEvent: vi.fn(),
      fadeOutForNextStep: fadeSpy,
      startUiTimer: vi.fn(),
      stopSummaryTimer: vi.fn(),
    });

    await transport.handleFinishGame();

    expect(fadeSpy).toHaveBeenCalledOnce();
    expect(finishSpy).toHaveBeenCalledWith('END5', 'host-tok');
    expect(setErrorMessage).toHaveBeenCalledWith(null);
    expect(setBusyAction).toHaveBeenLastCalledWith(false);
  });
});
