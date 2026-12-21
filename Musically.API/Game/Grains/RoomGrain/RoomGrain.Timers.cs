using Musically.API.Contracts;

namespace Musically.API.Game.Grains;

/// <summary>
/// Partial class hosting <see cref="RoomGrain"/> hydration, attachment, and Orleans timer orchestration
/// so <see cref="RoomGrain"/> stays comfortably below the 500-line ceiling.
/// </summary>
internal sealed partial class RoomGrain
{
    private async Task<RoomRuntimeState> EnsureHydratedAsync()
    {
        await TryHydrateStateAsync();
        return RequireState();
    }

    /// <summary>
    /// [Layer 3] Single-authority hydration seam: activates state from the persisted snapshot + event tail
    /// when the grain is cold. Returns <c>false</c> when no event-backed room exists for this key.
    /// </summary>
    private async Task<bool> TryHydrateStateAsync()
    {
        if (_state is not null)
        {
            return true;
        }

        RoomRuntimeState? restored = await lifecycle.TryHydrateRecoveredAsync(this.GetPrimaryKeyString(), CancellationToken.None);
        if (restored is null)
        {
            return false;
        }

        AttachRuntimeState(restored);
        return true;
    }

    private void AttachRuntimeState(RoomRuntimeState state)
    {
        _state = state;
        runtimeObserver?.OnRoomStateAttached(state);
        SyncTimers();
    }

    private void SyncTimers()
    {
        bool shouldTick = _state is not null && (
            _state.IsPlaying ||
            (_state.IsSummaryOrFinishedPhase && !_state.ScoreboardRevealCompleted) ||
            (_state.IsSummaryPhase && _state.AutoAdvanceEnabled) ||
            _state.Raffles.ActiveDraw?.Status == RaffleDrawStatus.Spinning);
        SyncTimer(ref _tickTimer, shouldTick, TimeSpan.FromMilliseconds(250), OnGrainTickTimerAsync);
        SyncTimer(ref _heartbeatTimer, _state is { RequiresHeartbeatPersistence: true }, TimeSpan.FromSeconds(2), OnGrainHeartbeatTimerAsync);
        SyncTimer(ref _inactivityTimer, _state is { IsFinished: false }, lifecycle.TimeoutOptions.CheckInterval, OnGrainInactivityTimerAsync);

        if (_state is { Status: RoomStatus.Finished } finished &&
            finished.HostConnectionIds.Count == 0 &&
            finished.DisplayConnectionIds.Count == 0 &&
            finished.ActiveConnectedPlayerCount() == 0)
        {
            DisposeTimers();
            this.DeactivateOnIdle();
        }
    }

    private void SyncTimer(ref IGrainTimer? timer, bool shouldRun, TimeSpan interval, Func<CancellationToken, Task> callback)
    {
        if (shouldRun && timer is null)
        {
            timer = this.RegisterGrainTimer(callback, new GrainTimerCreationOptions { DueTime = interval, Period = interval, KeepAlive = true });
        }
        else if (!shouldRun && timer is not null)
        {
            timer.Dispose();
            timer = null;
        }
    }

    private void DisposeTimers()
    {
        DisposeTimer(ref _tickTimer);
        DisposeTimer(ref _heartbeatTimer);
        DisposeTimer(ref _inactivityTimer);
    }

    private static void DisposeTimer(ref IGrainTimer? timer) { timer?.Dispose(); timer = null; }

    private Task OnGrainHeartbeatTimerAsync(CancellationToken ct) =>
        ct.IsCancellationRequested ? Task.CompletedTask : PublishHeartbeatIfActiveAsync();

    private Task OnGrainInactivityTimerAsync(CancellationToken ct) =>
        ct.IsCancellationRequested ? Task.CompletedTask : RunInactivityCheckAsync();

    private async Task OnGrainTickTimerAsync(CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested) { return; }

        GrainTickStepResult step = await RunTickStepAsync();
        if (step is { RequiresAutoAdvanceStart: true, AutoAdvancePrep: { } prep })
        {
            string roomCode = this.GetPrimaryKeyString();
            rounds.QueueExternalAutoAdvance(GrainFactory.GetGrain<IRoomGrain>(roomCode), roomCode, step.AutoAdvanceHostUserId, prep);
        }
    }
}
