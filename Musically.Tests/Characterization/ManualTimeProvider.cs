namespace Musically.Tests.Characterization;

public sealed class ManualTimeProvider : TimeProvider
{
    private long _utcTicks;

    public ManualTimeProvider(DateTimeOffset? initialUtc = null)
    {
        DateTimeOffset start = initialUtc ?? DateTimeOffset.UtcNow;
        _utcTicks = start.UtcTicks;
    }

    public override DateTimeOffset GetUtcNow() =>
        new(Interlocked.Read(ref _utcTicks), TimeSpan.Zero);

    public void Advance(TimeSpan delta)
    {
        if (delta <= TimeSpan.Zero)
        {
            return;
        }

        Interlocked.Add(ref _utcTicks, delta.Ticks);
    }
}
