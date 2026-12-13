namespace Musically.Tests.Infrastructure;

internal sealed class HotPathCallGuard
{
    public bool FailOnAnyCall { get; set; }
    public int CallCount { get; private set; }

    public void Record(string methodName)
    {
        CallCount++;
        if (FailOnAnyCall)
        {
            throw new InvalidOperationException($"Unexpected DB/store call '{methodName}' during hot-path execution.");
        }
    }
}
