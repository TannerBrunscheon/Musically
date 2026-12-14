using Musically.API.Contracts;
using Musically.API.Contracts.Replay;
using Musically.API.Game.Engine;

namespace Musically.API.Game.Events;

/// <summary>
/// [Layer 0] Mutable open-round builder used internally by <see cref="GameTapeReplayBuilder"/> during left-fold accumulation.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
internal sealed class OpenTapeRoundBuilder(
    Guid roundId,
    int roundNumber,
    int gameRoundNumber,
    int songNumber,
    string cleanTitle,
    string artistName,
    string? albumArtUrl,
    int durationMs,
    string initialTitleMask,
    string initialArtistMask,
    DateTimeOffset startedAtUtc,
    int startReplayOffsetMs)
{
    public Guid RoundId { get; } = roundId;
    public DateTimeOffset? PlaybackStartedAtUtc { get; set; }

    public GameTapeRoundDto ToDto(
        DateTimeOffset? endedAtUtc,
        int endReplayOffsetMs,
        IReadOnlyList<PlayerSummaryDto> leaderboard) =>
        new(
            RoundId,
            roundNumber,
            gameRoundNumber,
            songNumber,
            cleanTitle,
            artistName,
            albumArtUrl,
            durationMs,
            initialTitleMask,
            initialArtistMask,
            startedAtUtc,
            PlaybackStartedAtUtc,
            endedAtUtc,
            startReplayOffsetMs,
            endReplayOffsetMs,
            leaderboard);
}

/// <summary>
/// [Layer 0] Compressing timeline accumulator tracking active song windows and replay events for <see cref="GameTapeReplayBuilder"/>.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
internal sealed class GameTapeAccumulator(DateTimeOffset createdUtc)
{
    public const int MaxNonPlayingGapMs = 1000;

    private DateTimeOffset _lastUtc = createdUtc;
    private bool _hasEnteredFirstRound;
    private long _sequence;

    public int ReplayOffsetMs { get; private set; }
    public DateTimeOffset? FinishedAtUtc { get; set; }
    public OpenTapeRoundBuilder? ActiveRound { get; private set; }
    public List<GameTapeRoundDto> Rounds { get; } = [];
    public List<GameTapeEventDto> Events { get; } = [];

    public long NextSequence() => ++_sequence;

    public DateTimeOffset ClampChronologicalUtc(DateTimeOffset candidate, DateTimeOffset maxUtc)
    {
        DateTimeOffset boundedMax = maxUtc < _lastUtc ? _lastUtc : maxUtc;
        if (candidate < _lastUtc)
        {
            return _lastUtc;
        }

        return candidate > boundedMax ? boundedMax : candidate;
    }

    public int AdvanceClock(DateTimeOffset targetUtc, bool isPlayingInterval)
    {
        if (targetUtc <= _lastUtc)
        {
            return ReplayOffsetMs;
        }

        if (!_hasEnteredFirstRound)
        {
            _lastUtc = targetUtc;
            return ReplayOffsetMs;
        }

        double rawDelta = (targetUtc - _lastUtc).TotalMilliseconds;
        int deltaMs = rawDelta >= int.MaxValue ? int.MaxValue : (int)Math.Floor(rawDelta);
        int boundedDelta = isPlayingInterval ? deltaMs : Math.Min(deltaMs, MaxNonPlayingGapMs);

        ReplayOffsetMs += Math.Max(0, boundedDelta);
        _lastUtc = targetUtc;
        return ReplayOffsetMs;
    }

    public void OpenRound(OpenTapeRoundBuilder round)
    {
        _hasEnteredFirstRound = true;
        ActiveRound = round;
    }

    public void CloseOpenRound(
        DateTimeOffset endedAtUtc,
        int endReplayOffsetMs,
        IReadOnlyList<PlayerSummaryDto> leaderboard)
    {
        if (ActiveRound is null)
        {
            return;
        }

        Rounds.Add(ActiveRound.ToDto(endedAtUtc, endReplayOffsetMs, leaderboard));
        ActiveRound = null;
    }

    public void CloseOpenRoundIfNeeded(RoomRuntimeState state)
    {
        if (ActiveRound is null)
        {
            return;
        }

        IReadOnlyList<PlayerSummaryDto> leaderboard = state.BuildFullGameLeaderboard(Math.Max(0, state.CurrentGameRoundNumber));
        Rounds.Add(ActiveRound.ToDto(_lastUtc, ReplayOffsetMs, leaderboard));
        ActiveRound = null;
    }

    public void AddEvent(GameTapeEventDto evt) => Events.Add(evt);
}
