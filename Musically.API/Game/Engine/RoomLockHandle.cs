namespace Musically.API.Game.Engine;

/// <summary>
/// Async-disposable mutual-exclusion guard over a room's <see cref="SemaphoreSlim"/>.
/// Call <see cref="Release"/> explicitly as soon as pure state mutations finish (before any network or DB await);
/// <see cref="DisposeAsync"/> releases the semaphore idempotently on early returns or exceptions.
/// </summary>
public struct RoomLockHandle : IAsyncDisposable
{
    private SemaphoreSlim? _gate;

    internal RoomLockHandle(SemaphoreSlim gate) => _gate = gate;

    public void Release()
    {
        if (_gate is { } gate)
        {
            _gate = null;
            gate.Release();
        }
    }

    public ValueTask DisposeAsync()
    {
        Release();
        return ValueTask.CompletedTask;
    }
}
