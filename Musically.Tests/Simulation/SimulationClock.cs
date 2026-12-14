namespace Musically.Tests.Simulation;

/// <summary>
/// Fast deterministic monotonic clock for seeded game simulations (zero wall-clock calls).
/// </summary>
internal sealed class SimulationClock(DateTimeOffset initialUtc) : TimeProvider
{
    private DateTimeOffset _utcNow = initialUtc;

    public override DateTimeOffset GetUtcNow() => _utcNow;

    public DateTimeOffset UtcNow => _utcNow;

    public void AdvanceMs(long milliseconds)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(milliseconds);
        _utcNow = _utcNow.AddMilliseconds(milliseconds);
    }

    public void AdvanceSeconds(double seconds)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(seconds);
        _utcNow = _utcNow.AddSeconds(seconds);
    }
}
