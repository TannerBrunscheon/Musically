using System.Diagnostics;
using System.Text.Json;
using Musically.API.Contracts;
using Musically.API.Game.Events;

namespace Musically.Tests.Simulation;

public sealed class RoomDeterministicSimulationTests
{
    [Fact]
    public void DeterministicSimulation_ThousandSeededMultiRoundScenarios_PreserveInvariantsAndReplayParity()
    {
        const int scenarioCount = 1_000;
        Stopwatch stopwatch = Stopwatch.StartNew();

        long totalEvents = 0;
        for (int i = 0; i < scenarioCount; i++)
        {
            int seed = 10_000 + i;
            SimulationResult result = RoomSimulationRunner.RunSeed(seed);
            Assert.Equal(RoomStatus.Finished, result.FinalStatus);
            totalEvents += result.EventsEmitted;
        }

        stopwatch.Stop();
        Assert.True(totalEvents >= scenarioCount * 5, $"Expected meaningful multi-step simulations, observed {totalEvents} events.");
        Assert.True(
            stopwatch.Elapsed < TimeSpan.FromSeconds(15),
            $"Simulation harness took {stopwatch.Elapsed.TotalMilliseconds:F0} ms for {scenarioCount} seeds (budget < 15000 ms).");
    }

    [Fact]
    public void DeterministicSimulation_SameSeedProducesIdenticalEventStreamsAndFinalState()
    {
        SimulationOptions deterministicOptions = new(
            AllowMidGameCrashReplay: true,
            AllowNonDeterministicQueueOps: false,
            DriftAndDisconnectWeight: 1.0,
            MaxSteps: 260);

        for (int i = 0; i < 20; i++)
        {
            int seed = 42_000 + i;
            SimulationResult runA = RoomSimulationRunner.RunSeed(seed, deterministicOptions);
            SimulationResult runB = RoomSimulationRunner.RunSeed(seed, deterministicOptions);

            IReadOnlyList<RoomEventEnvelope> eventsA = runA.FinalState.EventStream.Envelopes;
            IReadOnlyList<RoomEventEnvelope> eventsB = runB.FinalState.EventStream.Envelopes;
            Assert.Equal(eventsA.Count, eventsB.Count);

            for (int e = 0; e < eventsA.Count; e++)
            {
                Assert.Equal(eventsA[e].Seq, eventsB[e].Seq);
                Assert.Equal(eventsA[e].OccurredAtUtc, eventsB[e].OccurredAtUtc);
                Assert.Equal(eventsA[e].Payload.Value?.GetType(), eventsB[e].Payload.Value?.GetType());
                string jsonA = JsonSerializer.Serialize(eventsA[e].Payload.Value!);
                string jsonB = JsonSerializer.Serialize(eventsB[e].Payload.Value!);
                Assert.Equal(jsonA, jsonB);
            }

            RoomInvariantChecker.AssertFullReplayParity(runA.FinalState, runB.FinalState, seed, runA.StepsExecuted);
        }
    }

    [Fact]
    public void DeterministicSimulation_BackwardDriftAndHostDisconnectStorm_NeverUnrevealsOrStalls()
    {
        SimulationOptions stormOptions = new(
            AllowMidGameCrashReplay: true,
            AllowNonDeterministicQueueOps: true,
            DriftAndDisconnectWeight: 2.2,
            MaxSteps: 280);

        int driftAdjustedRuns = 0;
        for (int i = 0; i < 250; i++)
        {
            int seed = 77_000 + i;
            SimulationResult result = RoomSimulationRunner.RunSeed(seed, stormOptions);
            Assert.Equal(RoomStatus.Finished, result.FinalStatus);

            if (result.FinalState.EventStream.Envelopes.Any(e =>
                e.Payload is PlaybackDriftAdjustedEvent or PlaybackPausedEvent))
            {
                driftAdjustedRuns++;
            }
        }

        Assert.True(driftAdjustedRuns > 100, $"Expected frequent drift/pause storm events, got {driftAdjustedRuns}/250.");
    }
}
