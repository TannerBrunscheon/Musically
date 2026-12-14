using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Game.Events;

namespace Musically.Tests.Simulation;

internal sealed record SimulationResult(
    int Seed,
    int StepsExecuted,
    int EventsEmitted,
    RoomStatus FinalStatus,
    RoomRuntimeState FinalState);

internal static class RoomSimulationRunner
{
    private static readonly DateTimeOffset SimulationEpochUtc = new(2024, 6, 1, 12, 0, 0, TimeSpan.Zero);

    public static SimulationResult RunSeed(int seed, SimulationOptions? options = null)
    {
        SimulationOptions effectiveOptions = options ?? new SimulationOptions();
        SimulationClock clock = new(SimulationEpochUtc);
        SimulationActionExecutor executor = new(seed, clock, effectiveOptions);

        RoomRuntimeState state = executor.CreateInitialRoom();
        int step = 0;

        while (step < effectiveOptions.MaxSteps && state.Status != RoomStatus.Finished)
        {
            step++;
            StepPreSnapshot before = RoomInvariantChecker.Capture(state);
            (RoomRuntimeState nextState, bool ranRoomTick) = executor.ExecuteNextStep(state, step);
            state = nextState;
            RoomInvariantChecker.AssertStepInvariants(state, in before, clock.UtcNow, ranRoomTick, seed, step);
        }

        if (state.Status != RoomStatus.Finished)
        {
            step++;
            StepPreSnapshot beforeFinish = RoomInvariantChecker.Capture(state);
            executor.ForceFinishIfActive(state);
            RoomInvariantChecker.AssertStepInvariants(state, in beforeFinish, clock.UtcNow, checkTickScheduleParity: false, seed, step);
        }

        RoomRuntimeState replayed = RoomEventStream.Replay(state.EventStream.Envelopes);
        RoomInvariantChecker.AssertFullReplayParity(state, replayed, seed, step);

        return new SimulationResult(seed, step, state.EventStream.Envelopes.Count, state.Status, state);
    }
}
